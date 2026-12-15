using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using LibVLCSharp;
using LibVLCSharp.Shared;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.ViewModels;
using Shotlink.Core.VideoPreview;
using Shotlink.Desktop.Views;

namespace Shotlink.Desktop;

/// <summary>
/// A Desktop-only, UI-agnostic orchestrator that owns the LibVLCSharp player lifecycle and the
/// play/stop/clear/open/close decision logic. It has exactly three collaborators:
///
/// <list type="bullet">
///   <item><see cref="IActivePlayer"/> (the <see cref="MainWindowViewModel"/>) — receives clip and
///     page changes.</item>
///   <item><see cref="VideoPlayerWindow"/> (the Avalonia window + <c>VideoView</c>) — the rendering
///     surface.</item>
///   <item><see cref="VideoMediaResolver"/> — resolves a <see cref="FileEntry"/> + project root to a
///     media path via <see cref="Projects.PathResolver"/> (no DB writes).</item>
/// </list>
///
/// The coordinator owns the <see cref="LibVLC"/> (app-lifetime, reused across reopen) and a reusable
/// <see cref="MediaPlayer"/> (disposed on close). It sets/clears <see cref="IPlayerSurface.Player"/>
/// to start/stop rendering and sets/clears the <see cref="Media"/> to switch clips. The window is a
/// dumb host. No <see cref="Shotlink.Core"/> type is referenced beyond the UI-agnostic glue.
/// </summary>
public sealed class VideoPlayerCoordinator : IDisposable, IAsyncDisposable
{
    private LibVLC? _libVlc;
    private readonly IActivePlayer _player;
    private readonly VideoMediaResolver _resolver;
    private readonly ILogger<VideoPlayerCoordinator> _logger;
    private readonly Action<string>? _notifyUser;
    private readonly Dispatcher _ui;
    private readonly object _gate = new();

    private MediaPlayer? _mediaPlayer;
    private IPlayerSurface? _surface;
    private VideoPlayerViewModel? _vm;
    private VideoPlayerWindow? _window;
    private FileEntry? _lastSelectedFile;
    private string? _lastProjectRoot;
    private bool _disposed;
    // Monotonic per-selection marker. Each selection change increments it; an in-flight
    // resolution that does not still carry the latest value is stale and is discarded before its
    // result is applied (Issue 1). Also read under _gate so Open()/OnPageChanged() observe a
    // consistent value with the assignment in OnSelectedClipChangedAsync.
    private int _requestSequence;
    private int _mediaGeneration;
    private EventHandler<EventArgs>? _playingHandler;
    private EventHandler<EventArgs>? _pausedHandler;
    private EventHandler<EventArgs>? _endedHandler;
    private EventHandler<EventArgs>? _errorHandler;
    private EventHandler<MediaPlayerPositionChangedEventArgs>? _positionHandler;
    // Tracks the fire-and-forget dispose of the shared MediaPlayer so Dispose() can complete any
    // in-flight dispose (from Close) before re-disposing, avoiding a double-dispose race.
    private Task? _disposeTask;
    private readonly List<Task> _playerDisposeTasks = new();

    // V1-28: LibVLC ignores Play()/Position once media has reached its end, so we remember the
    // current media path and reload it when the user plays or seeks after end-of-media.
    private string? _currentPath;
    private volatile bool _ended;
    private float? _pendingSeek;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerCoordinator"/> class. The native
    /// <see cref="LibVLC"/> engine is created only when the user opens the player.
    /// </summary>
    public VideoPlayerCoordinator(
        IActivePlayer player,
        VideoMediaResolver resolver,
        ILogger<VideoPlayerCoordinator> logger,
        Action<string>? notifyUser = null)
    {
        _player = player;
        _resolver = resolver;
        _logger = logger;
        _notifyUser = notifyUser;
        _ui = Dispatcher.UIThread;

        // Observe the single IActivePlayer (MainWindowViewModel): clip changes drive playback,
        // page changes stop+clear playback while keeping the window open (FR-6/FR-7/FR-8).
        _player.SelectedClipChanged += OnSelectedClipChangedAsync;
        _player.PageChanged += OnPageChanged;
    }

    /// <summary>
    /// Gets a value indicating whether the player window is currently open. Reflects the single
    /// source of truth (<see cref="IActivePlayer.IsPlayerOpen"/>).
    /// </summary>
    public bool IsPlayerOpen => _player.IsPlayerOpen;

    /// <summary>
    /// Gets the shared <see cref="MediaPlayer"/> the coordinator owns, or <c>null</c> when the window
    /// is closed. The window surfaces this on its <c>VideoView</c>; the coordinator owns the player's
    /// full lifecycle (create on open, dispose on close).
    /// </summary>
    public LibVLCSharp.Shared.MediaPlayer? MediaPlayer => _mediaPlayer;

    /// <summary>
    /// Opens the player window if closed, or closes it if open. Maps to the View &gt; Player toggle.
    /// </summary>
    public void Toggle()
    {
        lock (_gate)
        {
            // Guard on the actual window, not the binding, which flips IsPlayerOpen before the
            // command runs and would otherwise invert the Open/Close decision.
            if (_window is not null)
                Close();
            else
                Open();
        }
    }

    /// <summary>
    /// Opens the player window. Creates a fresh <see cref="MediaPlayer"/> (reusing the
    /// <see cref="LibVLC"/>), builds and shows the window, and replays the last-selected clip if one
    /// is already chosen (FR-3).
    /// </summary>
    public void Open()
    {
        lock (_gate)
        {
            if (_disposed || _window is not null)
                return;

            _logger.LogInformation("Opening video player window.");

            try
            {
                // A missing or broken native VLC runtime must not prevent project organization.
                // Initialize it only after the user asks to open the player.
                if (_libVlc is null)
                {
                    LibVLCSharp.Shared.Core.Initialize(InstalledVlc.GetDirectory());
                    _libVlc = new LibVLC(false, PlaybackFormat.EngineOptions);
                }
                _mediaPlayer = new MediaPlayer(_libVlc);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not initialize native video playback.");
                _notifyUser?.Invoke(ex is InstalledVlc.ConfigurationException
                    ? ex.Message
                    : "Video preview could not start. Check that VLC 3.x x64 is installed and that SHOTLINK_VLC_DIR points to its folder if you set it.");
                _mediaPlayer = null;
                _player.IsPlayerOpen = false;
                return;
            }
            WireEvents();

            var window = new VideoPlayerWindow(_logger);
            var vm = new VideoPlayerViewModel(this);
            window.SetViewModel(vm, this);
            _window = window;
            _vm = vm;
            _surface = window;
            window.Show();

            _player.IsPlayerOpen = true;
            // The shared player is assigned to the VideoView after the window loads (see
            // VideoPlayerWindow.OnLoaded), so the native rendering surface is parented inside this
            // window instead of floating separately as its own window.
            vm.HasMedia = false;
            vm.ClipLabel = string.Empty;
            // Reflect the player's current volume/mute on the slider and mute glyph.
            vm.SyncVolume();

            // If a clip was already selected before the window opened, resume it (FR-3). The replay
            // is gated to the Link page (Issue 3): opening on Shot/Transfer must not start a clip.
            _ = ReplaySelectionAsync();
        }
    }

    /// <summary>
    /// Closes the player window, disposes the <see cref="Media"/>/
    /// <see cref="MediaPlayer"/> (keeping the <see cref="LibVLC"/> alive for reopen, FR-12/NFR-6),
    /// clears the surface, and syncs <see cref="IActivePlayer.IsPlayerOpen"/> back to the menu
    /// checkmark.
    /// </summary>
    public void Close()
    {
        lock (_gate)
        {
            if (_window is null)
            {
                _logger.LogDebug("Close() called but _window is null; ignoring.");
                return;
            }

            _logger.LogInformation("Closing video player window. Player={Player}; Surface={Surface}.", _mediaPlayer is not null, _surface is not null);
            _requestSequence++;
            SetMedia(null);
            UnwireEvents();

            // Detach the shared player from the VideoView BEFORE disposing it. The player stays bound
            // to the surface until it is cleared here; if the surface's Player setter cannot reach the
            // VideoView (it lives in the window's ControlTemplate), the reference is held and a disposed
            // player is later touched as the window detaches — the native fault that crashes the app.
            var detached = _surface?.Player is not null;
            _surface?.Player = null;
            _logger.LogDebug("Close() detached surface (had player={Had}).", detached);
            _surface = null;
            _vm = null;

            var player = _mediaPlayer;
            _mediaPlayer = null;

            // Dispose LibVLC off the UI thread: its Dispose/Stop can deadlock or fault on the UI thread.
            if (player is not null)
                SchedulePlayerDispose(player);

            // Close the window so the OS releases it and the window's own Closed handler runs.
            // CloseFromCoordinator() sets the window's recursion guard so OnClosed does not call
            // _coordinator.Close() again (which would recurse).
            _window.CloseFromCoordinator();
            _window = null;

            _player.IsPlayerOpen = false;
        }
    }

    /// <summary>
    /// Handles a Link-clip selection change (FR-3, FR-4, FR-5). If the user is on the Shot or
    /// Transfer page the clip is ignored and playback is stopped/cleared (FR-6, FR-7). A null clip
    /// leaves the player idle (FR-4); an unavailable/missing file shows a message and plays nothing
    /// (FR-5).
    /// </summary>
    public async void OnSelectedClipChangedAsync(FileEntry? file, string? projectRoot)
    {
        // Assign the resume value under the same lock Open() reads it on, so a clip selection racing
        // an open/close cannot leave the resume fields inconsistent with the locked read. Also
        // bump the sequence here so the resolution below is validated against the newest selection
        // (Issue 1): an earlier selection whose resolution finishes late now carries an older
        // sequence and is discarded before its result is applied.
        int mySequence;
        lock (_gate)
        {
            _lastSelectedFile = file;
            _lastProjectRoot = projectRoot;
            _requestSequence++;
            mySequence = _requestSequence;
            if (_mediaPlayer is null)
                return;
        }

        try
        {
            var page = (AppPage)_player.ActivePage;
            if (page == AppPage.Shot || page == AppPage.Transfer)
            {
                _logger.LogInformation("Ignoring clip change while on {Page} (FR-6/FR-7).", page);
                StopAndClear();
                return;
            }

            if (file is null)
            {
                _logger.LogInformation("Clip deselected; player idle (FR-4).");
                StopAndClear();
                return;
            }

            var result = await Task.Run(() => _resolver.Resolve(file, projectRoot));

            // Discard a stale resolution: if a newer selection arrived while this one was resolving,
            // its result must not overwrite the new clip (Issue 1).
            await ApplyResolutionAsync(file, result, mySequence);
        }
        catch (Exception ex)
        {
            // async void: any throw (e.g. the ActivePage cast) is otherwise unhandled and can crash
            // the app. Log and surface a benign message so one bad selection never takes down the app.
            _logger.LogError(ex, "Failed to handle clip change for {FileId}.", file?.Id);
            ReportLoadFailure(mySequence);
        }
    }

    /// <summary>
    /// Handles an active-page change (FR-6, FR-7, FR-8). When the user leaves the Link page the
    /// player stops and clears playback but keeps the window open. When they return to Link the
    /// clip-change handler resumes playback.
    /// </summary>
    public void OnPageChanged(AppPage page)
    {
        lock (_gate)
        {
            // MainWindowViewModel publishes the new page's selection after this event.
            _requestSequence++;
            _lastSelectedFile = null;
            _lastProjectRoot = null;
            StopAndClear();
        }
    }

    /// <summary>
    /// Replays the retained selection on the Link page (Issues 2 and 3). Guards, under the gate, on
    /// a retained clip and the Link page before resolving and playing it. UI updates are posted to
    /// <c>_vm?</c>, so a replay with no open window (e.g. queued before the window opened) is a safe
    /// no-op; <see cref="Open"/> also drives the replay once the window exists. The sequence check
    /// (Issue 1) discards the replay when a newer selection has since arrived, so a stale
    /// continuation never overwrites the current clip.
    /// </summary>
    private async Task ReplaySelectionAsync()
    {
        FileEntry? replayFile;
        string? replayRoot;
        int mySequence;
        bool onLinkPage;
        lock (_gate)
        {
            replayFile = _lastSelectedFile;
            replayRoot = _lastProjectRoot;
            mySequence = _requestSequence;
            onLinkPage = _player.ActivePage is AppPage.Link or AppPage.Media;
        }

        // No retained selection, or the active page is not Link: this page never initiates playback
        // (Issue 3), so there is nothing to resume.
        if (replayFile is null || !onLinkPage)
            return;

        try
        {
            var result = await Task.Run(() => _resolver.Resolve(replayFile, replayRoot));

            await ApplyResolutionAsync(replayFile, result, mySequence);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to replay selection.");
            ReportLoadFailure(mySequence);
        }
    }

    // --- Transport controls (FR-10) ---

    /// <summary>Resumes playback.</summary>
    public void Play()
    {
        lock (_gate)
        {
            if (_ended && _currentPath is not null)
            {
                SetMedia(_currentPath); // restart from the beginning
                return;
            }

            _mediaPlayer?.Play();
        }
    }

    /// <summary>Pauses playback.</summary>
    public void Pause()
    {
        lock (_gate)
        {
            _mediaPlayer?.Pause();
        }
    }

    /// <summary>Stops playback and resets the scrubber; does not clear the media.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _mediaPlayer?.Stop();
            _ui.Post(() =>
            {
                _vm?.SetStopped(true);
                _vm?.UpdatePlaybackPosition(0f);
            });
        }
    }

    /// <summary>
    /// Gets or sets the volume as a 0–1 fraction on the shared <see cref="MediaPlayer"/> (whose
    /// <see cref="LibVLCSharp.Shared.MediaPlayer.Volume"/> is an int 0–100).
    /// </summary>
    public float Volume
    {
        get
        {
            lock (_gate)
            {
                return _mediaPlayer?.Volume is int v ? v / 100f : 0f;
            }
        }
        set
        {
            lock (_gate)
            {
                if (_mediaPlayer is not null)
                    _mediaPlayer.Volume = (int)(Math.Clamp(value, 0f, 1f) * 100);
            }
        }
    }

    /// <summary>Mutes or unmutes the shared <see cref="MediaPlayer"/>.</summary>
    public void SetMute(bool mute)
    {
        lock (_gate)
        {
            _mediaPlayer?.Mute = mute;
        }
    }

    /// <summary>Seeks the scrubber to a 0–1 position.</summary>
    public void Seek(float position)
    {
        lock (_gate)
        {
            if (_ended && _currentPath is not null)
            {
                // Reload, then apply the seek once playback has actually started (OnPlaying).

                SetMedia(_currentPath);
                _pendingSeek = Math.Clamp(position, 0f, 1f);
                return;
            }

            _mediaPlayer?.Position = Math.Clamp(position, 0f, 1f);
        }
    }

    // --- Internals ---

    private async Task ApplyResolutionAsync(FileEntry file, PathResolution? result, int sequence)
    {
        await _ui.InvokeAsync(() =>
        {
            lock (_gate)
            {
                if (sequence != _requestSequence || _vm is not { } vm)
                    return;

                if (result is not { Exists: true })
                {
                    StopAndClear(result?.IsAccessBlocked == true
                        ? "Approve the clip's media location to preview it."
                        : result?.IsAmbiguous == true
                            ? "Multiple files match this clip."
                            : "This clip could not be found.");
                    return;
                }

                if (PlaybackFormat.DemuxerForPath(result.ResolvedPath) is null)
                {
                    StopAndClear("This clip's format is not supported for preview.");
                    return;
                }

                SetMedia(result.ResolvedPath);
                vm.ClipLabel = file.FileName;
                vm.HasMedia = true;
            }
        });
    }

    private void ReportLoadFailure(int sequence)
    {
        _ui.Post(() =>
        {
            lock (_gate)
            {
                if (sequence == _requestSequence && _vm is { } vm)
                {
                    vm.ClipLabel = "This clip could not be loaded.";
                    vm.HasMedia = false;
                }
            }
        });
    }

    private void StopAndClear(string message = "")
    {
        lock (_gate)
        {
            SetMedia(null);
            if (_vm is not { } vm)
                return;

            vm.ClipLabel = message;
            vm.HasMedia = false;
            vm.SetStopped(true);
            vm.UpdatePlaybackPosition(0f);
        }
    }

    /// <summary>
    /// Sets the media on the shared <see cref="MediaPlayer"/>. Setting <paramref name="path"/> to
    /// <c>null</c> clears the media. Stop the previous input before replacing it.
    /// </summary>
    private void SetMedia(string? path)
    {
        lock (_gate)
        {
            if (_mediaPlayer is null)
                return;

            if (_currentPath is not null)
                _mediaPlayer.Stop();
            Interlocked.Increment(ref _mediaGeneration);
            _mediaPlayer.Media = null;
            _ended = false;
            _pendingSeek = null;
            _currentPath = path;
            if (path is not null && _libVlc is { } libVlc)
            {
                var demuxer = PlaybackFormat.DemuxerForPath(path);
                if (demuxer is null)
                {
                    _mediaPlayer.Media = null;
                    return;
                }
                // Force a supported container demuxer so a playlist with a video extension
                // cannot redirect playback to another location.
                using var media = new LibVLCSharp.Shared.Media(libVlc, path, FromType.FromPath,
                    $":demux={demuxer}", PlaybackFormat.SoftwareDecodingOption);
                _mediaPlayer.Media = media;
                // Media only loads the resource; Play() is required to start rendering.
                _mediaPlayer.Play();
            }
            else
            {
                _mediaPlayer.Media = null;
            }
        }
    }

    /// <summary>Subscribes to the shared <see cref="MediaPlayer"/> events so the view model can reflect playback state.</summary>
    private void WireEvents()
    {
        if (_mediaPlayer is null)
            return;

        // LibVLCSharp sends the event manager as sender. Capture the player so
        // queued UI updates can reject events from a player that has closed.
        var player = _mediaPlayer;
        _playingHandler = (_, e) => OnPlaying(player, e);
        _pausedHandler = (_, e) => OnPaused(player, e);
        _endedHandler = (_, e) => OnEndReached(player, e);
        _positionHandler = (_, e) => OnPositionChanged(player, e);
        _errorHandler = (_, e) => OnError(player, e);
        player.Playing += _playingHandler;
        player.Paused += _pausedHandler;
        player.EndReached += _endedHandler;
        player.PositionChanged += _positionHandler;
        player.EncounteredError += _errorHandler;
    }

    /// <summary>Raises <see cref="VideoPlayerViewModel.PlayingChanged"/> when playback begins.</summary>
    private void OnPlaying(object? sender, EventArgs e)
    {
        var generation = Volatile.Read(ref _mediaGeneration);
        _ui.Post(() =>
        {
            if (generation != Volatile.Read(ref _mediaGeneration) || !ReferenceEquals(sender, _mediaPlayer)) return;
            if (_pendingSeek is float seek && _mediaPlayer is { } mp)
            {
                _pendingSeek = null;
                mp.Position = seek;
            }
            _vm?.SetPlaying(true);
        });
    }

    /// <summary>Raises <see cref="VideoPlayerViewModel.PlayingChanged"/> when playback pauses.</summary>
    private void OnPaused(object? sender, EventArgs e)
    {
        var generation = Volatile.Read(ref _mediaGeneration);
        _ui.Post(() =>
        {
            if (generation == Volatile.Read(ref _mediaGeneration) && ReferenceEquals(sender, _mediaPlayer))
                _vm?.SetPlaying(false);
        });
    }

    /// <summary>
    /// Resets the scrubber and marks playback stopped when the media reaches its end.
    /// </summary>
    private void OnEndReached(object? sender, EventArgs e)
    {
        var generation = Volatile.Read(ref _mediaGeneration);
        _ui.Post(() =>
        {
            if (generation != Volatile.Read(ref _mediaGeneration) || !ReferenceEquals(sender, _mediaPlayer)) return;
            _ended = true;
            _vm?.SetStopped(true);
            _vm?.UpdatePlaybackPosition(0f);
        });
    }

    /// <summary>
    /// Pushes playback position to the view model so the scrubber reflects progress. Guarded by
    /// <c>_isCoordinatorUpdating</c> on the view model to avoid a seek loop.
    /// </summary>
    private void OnPositionChanged(object? sender, MediaPlayerPositionChangedEventArgs e)
    {
        var generation = Volatile.Read(ref _mediaGeneration);
        _ui.Post(() =>
        {
            if (generation == Volatile.Read(ref _mediaGeneration) && ReferenceEquals(sender, _mediaPlayer))
                _vm?.UpdatePlaybackPosition(e.Position);
        });
    }

    /// <summary>Logs a native playback error without throwing (NFR-5).</summary>
    private void OnError(object? sender, EventArgs e)
    {
        _logger.LogError("LibVLC playback error.");
        var generation = Volatile.Read(ref _mediaGeneration);
        _ui.Post(() =>
        {
            if (generation != Volatile.Read(ref _mediaGeneration) || !ReferenceEquals(sender, _mediaPlayer)) return;
            _vm?.ClipLabel = "This clip could not be decoded for preview.";
            _vm?.HasMedia = false;
            _vm?.SetStopped(true);
        });
    }

    /// <summary>Unsubscribes from the shared <see cref="MediaPlayer"/> events.</summary>
    private void UnwireEvents()
    {
        if (_mediaPlayer is null)
            return;

        _mediaPlayer.Playing -= _playingHandler;
        _mediaPlayer.Paused -= _pausedHandler;
        _mediaPlayer.EndReached -= _endedHandler;
        _mediaPlayer.PositionChanged -= _positionHandler;
        _mediaPlayer.EncounteredError -= _errorHandler;
        _playingHandler = _pausedHandler = _endedHandler = _errorHandler = null;
        _positionHandler = null;
    }

    /// <summary>
    /// Releases the shared <see cref="MediaPlayer"/>/
    /// <see cref="LibVLCSharp.Shared.Media"/> but intentionally keeps the app-lifetime
    /// <see cref="LibVLC"/> alive across reopen (FR-12, NFR-6). The <see cref="LibVLC"/> native
    /// engine is released here on final disposal.
    ///
    /// The shared MediaPlayer is disposed on worker tasks; await <see cref="DisposeAsync"/> during
    /// application shutdown so the engine outlives every player.
    /// </summary>
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>Asynchronously disposes every player before releasing the native LibVLC engine.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        Task[] playerDisposeTasks;
        LibVLC? libVlc;
        lock (_gate)
        {
            if (_disposed)
                return;

            _player.SelectedClipChanged -= OnSelectedClipChangedAsync;
            _player.PageChanged -= OnPageChanged;
            _requestSequence++;
            UnwireEvents();

            // Detach the shared player from the surface before disposing it (same ordering as Close()).
            _surface?.Player = null;
            _surface = null;
            _vm = null;

            var player = _mediaPlayer;
            _mediaPlayer = null;
            if (player is not null)
                SchedulePlayerDispose(player);

            playerDisposeTasks = _playerDisposeTasks.ToArray();
            _playerDisposeTasks.Clear();
            _disposeTask = null;
            libVlc = _libVlc;
            _libVlc = null;
            _disposed = true;
        }

        // Do not block Avalonia's dispatcher: native player disposal can emit callbacks that need it.
        await Task.WhenAll(playerDisposeTasks).ConfigureAwait(false);
        try
        {
            libVlc?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error disposing native LibVLC engine.");
        }

        _logger.LogDebug("VideoPlayerCoordinator.Dispose() complete.");
        GC.SuppressFinalize(this);
    }

    private void SchedulePlayerDispose(MediaPlayer player)
    {
        var task = Task.Run(() =>
        {
            try
            {
                player.Dispose();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error disposing shared MediaPlayer.");
            }
        });
        _playerDisposeTasks.Add(task);
        _disposeTask = Task.WhenAll(_playerDisposeTasks);
    }

    /// <summary>
    /// The <see cref="Dispose"/> task that disposes the shared <see cref="MediaPlayer"/>. Returns
    /// <see cref="Task.CompletedTask"/> when nothing was disposed. Callers that need to ensure the
    /// background dispose finished (e.g. shutdown, to await Close()'s fire-and-forget dispose) await
    /// this task.
    /// </summary>
    public Task DisposeTask => _disposeTask ?? Task.CompletedTask;
}

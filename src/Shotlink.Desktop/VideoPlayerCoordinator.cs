using System;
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
public sealed class VideoPlayerCoordinator : IDisposable
{
    private readonly LibVLC _libVlc;
    private readonly IActivePlayer _player;
    private readonly VideoMediaResolver _resolver;
    private readonly ILogger<VideoPlayerCoordinator> _logger;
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
    // Tracks the fire-and-forget dispose of the shared MediaPlayer so Dispose() can complete any
    // in-flight dispose (from Close) before re-disposing, avoiding a double-dispose race.
    private Task? _disposeTask;

    // V1-28: LibVLC ignores Play()/Position once media has reached its end, so we remember the
    // current media path and reload it when the user plays or seeks after end-of-media.
    private string? _currentPath;
    private volatile bool _ended;
    private float? _pendingSeek;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerCoordinator"/> class. The
    /// <see cref="LibVLC"/> is constructed here as the single, app-lifetime native engine.
    /// </summary>
    public VideoPlayerCoordinator(
        IActivePlayer player,
        VideoMediaResolver resolver,
        ILogger<VideoPlayerCoordinator> logger)
    {
        // enableDebugLogs:false keeps native libvlc log spam out of the console; the coordinator
        // logs its own transitions through the injected logger.
        _libVlc = new LibVLC(enableDebugLogs: false);
        _player = player;
        _resolver = resolver;
        _logger = logger;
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
            if (_window is not null)
                return;

            _logger.LogInformation("Opening video player window.");

            _mediaPlayer = new MediaPlayer(_libVlc);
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
            SetMedia(null);
            _mediaPlayer?.Stop();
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
                _disposeTask = Task.Run(() =>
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
            if (mySequence != _requestSequence)
            {
                _logger.LogInformation("Discarding stale clip {FileId} resolution (Issue 1).", file.Id);
                return;
            }

            await PlayClipAsync(file, projectRoot, result);
        }
        catch (Exception ex)
        {
            // async void: any throw (e.g. the ActivePage cast) is otherwise unhandled and can crash
            // the app. Log and surface a benign message so one bad selection never takes down the app.
            _logger.LogError(ex, "Failed to handle clip change for {FileId}.", file?.Id);
            _ui.Post(() =>
            {
                _vm?.ClipLabel = "This clip could not be loaded.";
                _vm?.HasMedia = false;
            });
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
            if (page is AppPage.Link or AppPage.Media)
            {
                // Returning to Link: re-resolve the retained selection so the player resumes the
                // clip instead of staying idle (Issue 2). The window may or may not be open — the
                // replay handles both cases, and it is sequence-guarded so a newer selection wins.
                _ = ReplaySelectionAsync();
                return;
            }

            _logger.LogInformation("Stopping playback because the active page is {Page} (FR-6/FR-7).", page);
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

            // Discard a stale replay: a newer selection arrived after the replay was queued
            // (Issue 1).
            if (mySequence != _requestSequence)
                return;

            if (result is null || !result.Exists)
            {
                _ui.Post(() =>
                {
                    _vm?.ClipLabel = "This clip could not be found.";
                    _vm?.HasMedia = false;
                });
                SetMedia(null);
                return;
            }

            await PlayClipAsync(replayFile, replayRoot, result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to replay selection.");
            _ui.Post(() =>
            {
                _vm?.ClipLabel = "This clip could not be loaded.";
                _vm?.HasMedia = false;
            });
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
                _pendingSeek = Math.Clamp(position, 0f, 1f);
                SetMedia(_currentPath);
                return;
            }

            _mediaPlayer?.Position = Math.Clamp(position, 0f, 1f);
        }
    }

    // --- Internals ---

    /// <summary>
    /// Resolves and plays <paramref name="file"/>. Resolution runs off the UI thread (NFR-3); UI
    /// updates are posted to the dispatcher. When <paramref name="existingResult"/> is supplied it is
    /// the already-resolved result from the caller (used to avoid resolving twice).
    /// </summary>
    private async Task PlayClipAsync(FileEntry file, string? projectRoot, PathResolution? existingResult = null)
    {
        var result = existingResult ?? await Task.Run(() => _resolver.Resolve(file, projectRoot));
        if (result is null || !result.Exists)
        {
            _ui.Post(() =>
            {
                _vm?.ClipLabel = "This clip could not be found.";
                _vm?.HasMedia = false;
            });
            SetMedia(null);
            return;
        }

        _logger.LogInformation("Playing clip {Path}", result.ResolvedPath);
        SetMedia(result.ResolvedPath);
        _ui.Post(() =>
        {
            _vm?.ClipLabel = file.FileName;
            _vm?.HasMedia = true;
        });
    }

    /// <summary>
    /// Stops and clears playback but keeps the window open. Used when the user leaves the Link page
    /// or deselects a clip.
    /// </summary>
    private void StopAndClear()
    {
        lock (_gate)
        {
            SetMedia(null);
            _mediaPlayer?.Stop();
            _ui.Post(() =>
            {
                _vm?.HasMedia = false;
                _vm?.SetStopped(true);
                _vm?.UpdatePlaybackPosition(0f);
            });
        }
    }

    /// <summary>
    /// Sets the media on the shared <see cref="MediaPlayer"/>. Setting <paramref name="path"/> to
    /// <c>null</c> clears the media. The old media is disposed before the new one is assigned.
    /// </summary>
    private void SetMedia(string? path)
    {
        lock (_gate)
        {
            if (_mediaPlayer is null)
                return;

            _mediaPlayer.Media?.Dispose();
            _ended = false;
            _currentPath = path;
            if (path is not null)
            {
                var media = new LibVLCSharp.Shared.Media(_libVlc, new Uri(path));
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

        _mediaPlayer.Playing += OnPlaying;
        _mediaPlayer.Paused += OnPaused;
        _mediaPlayer.EndReached += OnEndReached;
        _mediaPlayer.PositionChanged += OnPositionChanged;
        _mediaPlayer.EncounteredError += OnError;
    }

    /// <summary>Raises <see cref="VideoPlayerViewModel.PlayingChanged"/> when playback begins.</summary>
    private void OnPlaying(object? sender, EventArgs e)
    {
        if (_pendingSeek is float seek && _mediaPlayer is { } mp)
        {
            _pendingSeek = null;
            mp.Position = seek;
        }

        _ui.Post(() => _vm?.SetPlaying(true));
    }

    /// <summary>Raises <see cref="VideoPlayerViewModel.PlayingChanged"/> when playback pauses.</summary>
    private void OnPaused(object? sender, EventArgs e)
    {
        _ui.Post(() => _vm?.SetPlaying(false));
    }

    /// <summary>
    /// Resets the scrubber and marks playback stopped when the media reaches its end.
    /// </summary>
    private void OnEndReached(object? sender, EventArgs e)
    {
        _ended = true;
        _ui.Post(() =>
        {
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
        _ui.Post(() => _vm?.UpdatePlaybackPosition(e.Position));
    }

    /// <summary>Logs a native playback error without throwing (NFR-5).</summary>
    private void OnError(object? sender, EventArgs e)
    {
        _logger.LogError("LibVLC playback error.");
    }

    /// <summary>Unsubscribes from the shared <see cref="MediaPlayer"/> events.</summary>
    private void UnwireEvents()
    {
        if (_mediaPlayer is null)
            return;

        _mediaPlayer.Playing -= OnPlaying;
        _mediaPlayer.Paused -= OnPaused;
        _mediaPlayer.EndReached -= OnEndReached;
        _mediaPlayer.PositionChanged -= OnPositionChanged;
        _mediaPlayer.EncounteredError -= OnError;
    }

    /// <summary>
    /// Releases the shared <see cref="MediaPlayer"/>/
    /// <see cref="LibVLCSharp.Shared.Media"/> but intentionally keeps the app-lifetime
    /// <see cref="LibVLC"/> alive across reopen (FR-12, NFR-6). The <see cref="LibVLC"/> native
    /// engine is released here on final disposal.
    ///
    /// The shared MediaPlayer is disposed on a background task; call <see cref="DisposeTask"/> to
    /// obtain that task (e.g. on shutdown, to complete Close()'s fire-and-forget dispose before
    /// re-disposing). The LibVLC engine dispose itself is synchronous.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        Task disposeTask;
        lock (_gate)
        {
            UnwireEvents();

            // Detach the shared player from the surface before disposing it (same ordering as Close()).
            _surface?.Player = null;
            _surface = null;
            _vm = null;

            var player = _mediaPlayer;
            _mediaPlayer = null;

            // If Close() started a fire-and-forget dispose, complete it before re-disposing so the
            // two dispose tasks cannot race on the same shared MediaPlayer.
            if (_disposeTask is not null)
            {
                var pending = _disposeTask;
                _disposeTask = null;
                pending.Wait();
            }

            // Dispose LibVLC off the UI thread; its Dispose/Stop can deadlock or fault on the UI thread.
            if (player is not null)
            {
                _disposeTask = Task.Run(() =>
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
                disposeTask = _disposeTask;
            }
            else
            {
                disposeTask = Task.CompletedTask;
            }

            _libVlc?.Dispose();
        }
        _logger.LogDebug("VideoPlayerCoordinator.Dispose() complete.");
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The <see cref="Dispose"/> task that disposes the shared <see cref="MediaPlayer"/>. Returns
    /// <see cref="Task.CompletedTask"/> when nothing was disposed. Callers that need to ensure the
    /// background dispose finished (e.g. shutdown, to await Close()'s fire-and-forget dispose) await
    /// this task.
    /// </summary>
    public Task DisposeTask => _disposeTask ?? Task.CompletedTask;
}

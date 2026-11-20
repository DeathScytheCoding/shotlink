using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Shotlink.Core.VideoPreview;

namespace Shotlink.Desktop;

/// <summary>
/// Backs the standalone <see cref="VideoPlayerWindow"/>. Owns only the UI-facing state the transport,
/// scrubber, volume, and clip/empty labels read; every real playback decision lives on the
/// <see cref="VideoPlayerCoordinator"/>, which owns the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>.
///
/// The window is a "dumb host": <see cref="VideoPlayerWindow"/> sets its <c>VideoView.Player</c> from the
/// coordinator, and this view model mirrors playback state so controls stay in sync.
///
/// The transport enable flags (Play / Pause / Stop) are owned by the UI-agnostic
/// <see cref="TransportEnableState"/> in Core, so the enable rules stay shared with the coordinator's
/// playback decisions and testable without a native LibVLC/Avalonia host.
/// </summary>
public partial class VideoPlayerViewModel : ObservableObject
{
    private readonly VideoPlayerCoordinator? _coordinator;
    private float _playbackPosition;

    /// <summary>
    /// Guards <see cref="PlaybackPosition"/> updates that originate from the coordinator (playback
    /// progress) so they do not trigger a seek loop. User-initiated slider changes seek instead.
    /// </summary>
    private bool _isCoordinatorUpdating;

    /// <summary>
    /// The UI-agnostic transport enable state. Lives in Core so the enable rules are shared with tests
    /// and cannot drift from the coordinator's playback decisions.
    /// </summary>
    private readonly TransportEnableState _transport;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerViewModel"/> class bound to the owning
    /// <see cref="VideoPlayerCoordinator"/>.
    ///
    /// The coordinator is accepted as nullable so the design-time preview can construct the view model
    /// without a live coordinator (which owns a native LibVLC engine and cannot run in the designer).
    /// Every coordinator call is guarded, so a design-time instance is a fully inert stub.
    /// </summary>
    public VideoPlayerViewModel(VideoPlayerCoordinator? coordinator)
    {
        _coordinator = coordinator;
        _transport = new TransportEnableState(hasMedia: false, isPlaying: false, isStopped: true, position: 0f);

        // Re-evaluate the bound enable flags whenever the shared state changes. Subscribe to both the
        // media/position events and the playing event so every transition (load, play, pause, stop,
        // position) re-evaluates CanPlay / CanPause / CanStop / CanMute.
        void RefreshEnableFlags()
        {
            OnPropertyChanged(nameof(CanPlay));
            OnPropertyChanged(nameof(CanPause));
            OnPropertyChanged(nameof(CanStop));
            OnPropertyChanged(nameof(CanMute));
        }
        _transport.HasMediaChanged += (_, _) => RefreshEnableFlags();
        _transport.IsPlayingChanged += (_, _) => RefreshEnableFlags();
    }

    /// <summary>
    /// Gets or sets the resolved clip name, or the user-facing message shown when no clip is loaded.
    /// </summary>
    [ObservableProperty]
    private string _clipLabel = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether media is currently loaded. Drives the empty-state
    /// visibility and transport enablement (FR-10).
    /// </summary>
    [ObservableProperty]
    private bool _hasMedia;

    /// <summary>
    /// Gets or sets a value indicating whether playback is currently running. Drives Play/Pause glyphs.
    /// When playback begins, the stopped state is cleared (playing implies not-stopped).
    /// </summary>
    [ObservableProperty]
    private bool _isPlaying;

    /// <summary>
    /// Gets or sets a value indicating whether playback is in the stopped state (after Stop, end-of-media,
    /// or clear). It drives Stop enablement alongside position (FR-10): Stop is disabled at the very
    /// beginning (position 0, not playing) and while stopped.
    /// </summary>
    [ObservableProperty]
    private bool _isStopped;

    /// <summary>
    /// Gets or sets the scrubber position as a 0–1 fraction. Bound two-way to the transport scrubber:
    /// user drags seek the media (via <see cref="VideoPlayerCoordinator.Seek(float)"/>), while the
    /// coordinator updates it to reflect playback progress without re-seeking.
    /// </summary>
    public float PlaybackPosition
    {
        get => _playbackPosition;
        set
        {
            if (Math.Abs(_playbackPosition - value) < 0.0001f)
                return;
            _playbackPosition = value;
            OnPropertyChanged();
            if (!_isCoordinatorUpdating)
                _coordinator?.Seek(value);
        }
    }

    /// <summary>
    /// Gets a value indicating whether Play can run. False when no media is loaded or when playback is
    /// already running, so the UI never invites a redundant Play (FR-10).
    /// </summary>
    public bool CanPlay => _transport.CanPlay;

    /// <summary>
    /// Gets a value indicating whether Pause can run. Disabled when no media is loaded or when playback
    /// is not running, so the UI never invites a redundant Pause (FR-10).
    /// </summary>
    public bool CanPause => _transport.CanPause;

    /// <summary>
    /// Gets a value indicating whether Stop can run. Disabled when no media is loaded, when playback is
    /// at the very beginning (position 0 and not playing), or after Stop/end-of-media, so the UI never
    /// invites a redundant Stop (FR-10).
    /// </summary>
    public bool CanStop => _transport.CanStop;

    /// <summary>
    /// Gets a value indicating whether Mute can run. Enabled whenever media is loaded and disabled only
    /// when nothing is loaded, so Mute is always available once a clip is loaded.
    /// </summary>
    public bool CanMute => _transport.CanMute;

    partial void OnHasMediaChanged(bool value) => _transport.HasMedia = value;

    /// <summary>
    /// The current volume as a 0–1 fraction, mirrored onto the shared
    /// <see cref="LibVLCSharp.Shared.MediaPlayer"/> (whose Volume is an int 0–100).
    /// Two-way bound to the volume slider.
    /// </summary>
    [ObservableProperty]
    private float _volume = 1f;

    partial void OnVolumeChanged(float value) => _coordinator?.Volume = value;

    /// <summary>
    /// Initializes the volume/mute state from the shared player. Called once when the window opens
    /// so the slider and mute glyph reflect the player's current state.
    /// </summary>
    public void SyncVolume()
    {
        Volume = _coordinator?.Volume ?? 1f;
        OnPropertyChanged(nameof(MuteGlyph));
    }

    /// <summary>Resumes playback.</summary>
    [RelayCommand]
    private void Play() => _coordinator?.Play();

    /// <summary>Pauses playback.</summary>
    [RelayCommand]
    private void Pause() => _coordinator?.Pause();

    /// <summary>Stops playback and resets the scrubber; does not clear the media.</summary>
    [RelayCommand]
    private void Stop() => _coordinator?.Stop();

    /// <summary>Seeks the scrubber to the given 0–1 position.</summary>
    public void SetPosition(float position) => _coordinator?.Seek(position);

    /// <summary>
    /// Gets or sets a value indicating whether audio is muted. Drives the mute toggle button glyph.
    /// </summary>
    [ObservableProperty]
    private bool _isMuted;

    /// <summary>The glyph shown on the mute button: muted or unmuted.</summary>
    public string MuteGlyph => IsMuted ? "🔇" : "🔊";

    partial void OnIsMutedChanged(bool value) => _coordinator?.SetMute(value);

    /// <summary>Toggles mute on the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>.</summary>
    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    /// <summary>
    /// Reflects a playback-state change from the coordinator. When playback begins, the stopped state is
    /// cleared (playing implies not-stopped). The shared <see cref="TransportEnableState"/> re-evaluates
    /// the transport enable flags on each change.
    /// </summary>
    public void SetPlaying(bool isPlaying)
    {
        IsPlaying = isPlaying;
        _transport.SetPlaying(isPlaying);
    }

    /// <summary>
    /// Reflects a stopped-state change from the coordinator. While stopped, the Stop control is disabled
    /// (FR-10).
    /// </summary>
    public void SetStopped(bool isStopped)
    {
        IsStopped = isStopped;
        _transport.SetStopped(isStopped);
    }

    /// <summary>
    /// Updates the scrubber to reflect playback progress without triggering a seek. Also feeds the
    /// position to <see cref="TransportEnableState"/> so Stop/Play enablement re-evaluates.
    /// </summary>
    public void UpdatePlaybackPosition(float position)
    {
        _transport.SetPosition(position);
        _isCoordinatorUpdating = true;
        PlaybackPosition = position;
        _isCoordinatorUpdating = false;
    }
}

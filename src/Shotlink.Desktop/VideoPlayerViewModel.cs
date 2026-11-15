using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Shotlink.Desktop;

/// <summary>
/// Backs the standalone <see cref="VideoPlayerWindow"/>. Owns only the UI-facing state the transport,
/// scrubber, volume, and clip/empty labels read; every real playback decision lives on the
/// <see cref="VideoPlayerCoordinator"/>, which owns the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>.
///
/// The window is a "dumb host": <see cref="VideoPlayerWindow"/> sets its <c>VideoView.Player</c> from the
/// coordinator, and this view model mirrors playback state so controls stay in sync.
/// </summary>
public partial class VideoPlayerViewModel : ObservableObject
{
    private readonly VideoPlayerCoordinator _coordinator;
    private float _playbackPosition;

    /// <summary>
    /// Guards <see cref="PlaybackPosition"/> updates that originate from the coordinator (playback
    /// progress) so they do not trigger a seek loop. User-initiated slider changes seek instead.
    /// </summary>
    private bool _isCoordinatorUpdating;

    /// <summary>
    /// Initializes a new instance of the <see cref="VideoPlayerViewModel"/> class bound to the owning
    /// <see cref="VideoPlayerCoordinator"/>.
    /// </summary>
    public VideoPlayerViewModel(VideoPlayerCoordinator coordinator)
    {
        _coordinator = coordinator;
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
    /// </summary>
    [ObservableProperty]
    private bool _isPlaying;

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
                _coordinator.Seek(value);
        }
    }

    /// <summary>
    /// Gets a value indicating whether transport controls can run. False when no media is loaded, so the
    /// UI never invites action that has nothing to drive it (FR-10).
    /// </summary>
    public bool CanTransport => HasMedia;

    /// <summary>
    /// The current volume as a 0–1 fraction, read from the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>.
    /// </summary>
    public float Volume => _coordinator.Volume;

    /// <summary>Resumes playback.</summary>
    [RelayCommand(CanExecute = nameof(CanTransport))]
    private void Play()
    {
        System.Diagnostics.Debug.WriteLine($"[VM] Play() CanTransport={CanTransport} HasMedia={HasMedia}");
        _coordinator.Play();
    }

    /// <summary>Pauses playback.</summary>
    [RelayCommand(CanExecute = nameof(CanTransport))]
    private void Pause() => _coordinator.Pause();

    /// <summary>Stops playback and resets the scrubber; does not clear the media.</summary>
    [RelayCommand(CanExecute = nameof(CanTransport))]
    private void Stop() => _coordinator.Stop();

    /// <summary>Seeks the scrubber to the given 0–1 position.</summary>
    public void SetPosition(float position) => _coordinator.Seek(position);

    /// <summary>Sets the volume (0–1) on the shared <see cref="LibVLCSharp.Shared.MediaPlayer"/>.</summary>
    public void SetVolume(float volume) => _coordinator.Volume = volume;

    /// <summary>Reflects a playback-state change from the coordinator.</summary>
    public void SetPlaying(bool isPlaying) => IsPlaying = isPlaying;

    /// <summary>
    /// Updates the scrubber to reflect playback progress without triggering a seek.
    /// </summary>
    public void UpdatePlaybackPosition(float position)
    {
        _isCoordinatorUpdating = true;
        PlaybackPosition = position;
        _isCoordinatorUpdating = false;
    }
}

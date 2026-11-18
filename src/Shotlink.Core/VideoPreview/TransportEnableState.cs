namespace Shotlink.Core.VideoPreview;

/// <summary>
/// UI-agnostic transport enable state for the standalone video player. It owns the pure enable/disable
/// logic for the Play / Pause / Stop transport controls and the Mute control so the Desktop view model
/// (and any test host) can share one source of truth without touching Avalonia or LibVLCSharp.
///
/// The rules (FR-10):
///   - Play is enabled when media is loaded and playback is not currently running (loaded-at-start or
///     paused; disabled while playing, so the UI never invites a redundant Play).
///   - Pause is enabled only while playback is running.
///   - Stop is enabled when media is loaded AND playback is underway (playing or paused with position > 0).
///     It is disabled at the very beginning (position 0, not playing) and while stopped, so at start only
///     Play is enabled.
///   - Mute is enabled whenever media is loaded and disabled only when nothing is loaded; otherwise it is
///     always enabled.
///
/// The enable flags are derived from actual playback (position > 0 or playing), not merely from media
/// being loaded, so callers must feed the current position back via <see cref="SetPosition"/>.
/// </summary>
public sealed class TransportEnableState
{
    private bool _hasMedia;
    private bool _isPlaying;
    private bool _isStopped;
    private float _position;

    /// <summary>
    /// Initializes a new instance of the <see cref="TransportEnableState"/> class.
    /// </summary>
    /// <param name="hasMedia">Whether media is currently loaded.</param>
    /// <param name="isPlaying">Whether playback is currently running.</param>
    /// <param name="isStopped">Whether playback is in the stopped state (after Stop / end-of-media).</param>
    /// <param name="position">The current playback position as a 0–1 fraction.</param>
    public TransportEnableState(bool hasMedia, bool isPlaying, bool isStopped, float position)
    {
        _hasMedia = hasMedia;
        _isPlaying = isPlaying;
        _isStopped = isStopped;
        _position = position;
    }

    /// <summary>Gets or sets whether media is currently loaded.</summary>
    public bool HasMedia
    {
        get => _hasMedia;
        set
        {
            if (_hasMedia == value)
                return;
            _hasMedia = value;
            HasMediaChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets or sets whether playback is currently running.</summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        set
        {
            if (_isPlaying == value)
                return;
            _isPlaying = value;
            if (value)
                _isStopped = false; // playing implies not-stopped
            IsPlayingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets or sets whether playback is in the stopped state (after Stop / end-of-media).</summary>
    public bool IsStopped
    {
        get => _isStopped;
        set
        {
            if (_isStopped == value)
                return;
            _isStopped = value;
            HasMediaChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets or sets the current playback position as a 0–1 fraction.</summary>
    public float Position
    {
        get => _position;
        set
        {
            if (Math.Abs(_position - value) < 0.0001f)
                return;
            _position = value;
            HasMediaChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Gets a value indicating whether Play can run. Enabled when media is loaded and playback is not
    /// currently running, so Play is the only transport control available at the very beginning
    /// (position 0, not playing) and remains available while paused; disabled while playing so the UI
    /// never invites a redundant Play.
    /// </summary>
    public bool CanPlay => _hasMedia && !_isPlaying;

    /// <summary>
    /// Gets a value indicating whether Pause can run. Enabled only while playback is running, so the UI
    /// never invites a redundant Pause (disabled when no media is loaded, at the very beginning, and when
    /// already paused).
    /// </summary>
    public bool CanPause => _hasMedia && _isPlaying;

    /// <summary>
    /// Gets a value indicating whether Stop can run. Enabled when media is loaded AND playback is underway
    /// (playing or paused with position > 0); disabled when no media is loaded, at the very beginning
    /// (position 0 and not playing), or while stopped.
    /// </summary>
    public bool CanStop => _hasMedia && !_isStopped && (_position > 0f || _isPlaying);

    /// <summary>
    /// Gets a value indicating whether Mute can run. Enabled whenever media is loaded and disabled only
    /// when nothing is loaded, so Mute is always available once a clip is loaded.
    /// </summary>
    public bool CanMute => _hasMedia;

    /// <summary>
    /// Raised whenever a property that feeds the enable flags changes, so the bound UI can re-evaluate
    /// <see cref="CanPlay"/>, <see cref="CanPause"/>, <see cref="CanStop"/>, and <see cref="CanMute"/>.
    /// </summary>
    public event EventHandler? HasMediaChanged;

    /// <summary>
    /// Raised when the playing flag changes. Mirrors <see cref="HasMediaChanged"/> semantics for callers
    /// that want to distinguish the source of a re-evaluation.
    /// </summary>
    public event EventHandler? IsPlayingChanged;

    /// <summary>Signals that playback began or resumed.</summary>
    public void SetPlaying(bool isPlaying) => IsPlaying = isPlaying;

    /// <summary>Signals that playback reached a stopped state (Stop / end-of-media). Playing is cleared
    /// (end-of-media / Stop both halt playback) and the position is reset to 0 to match the coordinator,
    /// which calls <c>UpdatePlaybackPosition(0f)</c> alongside <c>SetStopped(true)</c>.</summary>
    public void SetStopped(bool isStopped)
    {
        // Reset the playing flag BEFORE raising the event so the bound UI reads a consistent
        // state (not playing) when it re-evaluates CanPlay / CanPause. Setting it via the
        // IsPlaying setter also fires IsPlayingChanged, guaranteeing the re-evaluation happens.
        IsPlaying = false;
        IsStopped = isStopped;
        if (isStopped)
            _position = 0f;
    }

    /// <summary>Feeds the current position back so Stop/Play enablement re-evaluates.</summary>
    public void SetPosition(float position) => Position = position;
}

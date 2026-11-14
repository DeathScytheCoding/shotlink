using LibVLCSharp.Shared;

namespace Shotlink.Desktop;

/// <summary>
/// The rendering surface the <see cref="VideoPlayerCoordinator"/> drives. Implemented by
/// <see cref="VideoPlayerWindow"/> (which owns the <c>vlc:VideoView</c>). The coordinator sets
/// <see cref="Player"/> to start/stop rendering and the coordinator owns the <see cref="MediaPlayer"/>
/// instance, so the surface never constructs or disposes it.
///
/// The interface is intentionally free of LibVLCSharp window types beyond the shared
/// <see cref="MediaPlayer"/>, keeping the coordinator's dependency on the surface minimal and
/// testable with a fake surface (no native video surface required).
/// </summary>
public interface IPlayerSurface
{
    /// <summary>
    /// Gets or sets the media player bound to the video surface. Setting a non-null player starts
    /// rendering the shared <see cref="MediaPlayer"/>; setting <c>null</c> clears it. The coordinator
    /// owns the <see cref="MediaPlayer"/> lifecycle, so the surface must not dispose the value.
    /// </summary>
    MediaPlayer? Player { get; set; }
}

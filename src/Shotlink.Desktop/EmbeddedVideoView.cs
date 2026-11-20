using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Platform;
using LibVLCSharp.Shared;

namespace Shotlink.Desktop;

/// <summary>
/// A LibVLCSharp-backed video view that embeds VLC's native render window inside the Avalonia visual
/// tree via <see cref="NativeControlHost"/>, instead of letting it float as a separate top-level
/// window (the "airspace problem").
///
/// The official <c>LibVLCSharp.Avalonia.VideoView</c> renders into its own OS-level window on every
/// platform (on Windows this surfaces as a floating <c>vlc (Direct3D11 output)</c> window). That
/// window is positioned over the control but is not a child of the application, so it can drift out
/// of its cell, show the VLC label, and swallow pointer presses. The durable fix is to make LibVLC's
/// render surface a genuine child window of the Avalonia host: <see cref="CreateNativeControlCore"/>
/// returns the native handle that Avalonia allocates for this control, and we hand that handle to the
/// <see cref="MediaPlayer"/> via <see cref="MediaPlayer.Hwnd"/> (Windows), <see cref="MediaPlayer.XWindow"/>
/// (Linux), or <see cref="MediaPlayer.NsObject"/> (macOS). The native window therefore becomes a child
/// of the Avalonia surface and is clipped/positioned to the host's bounds automatically.
///
/// This mirrors the widely used <c>EmbeddedVideoView</c> pattern (see
/// github.com/winkmichael/EmbeddedVideoView.Avalonia) and the LibVLCSharp/Avalonia airspace guidance.
/// It has no dependencies beyond LibVLCSharp and Avalonia.
/// </summary>
/// <remarks>
/// Usage in XAML:
/// <code>
/// <local:EmbeddedVideoView x:Name="VideoView" HorizontalAlignment="Stretch" VerticalAlignment="Stretch" />
/// </code>
/// Then bind <see cref="MediaPlayer"/> from code. Do <b>not</b> pre-set <see cref="MediaPlayer.AspectRatio"/>
/// before playback starts — it makes LibVLC open a secondary output window alongside the embedded one.
/// </remarks>
public class EmbeddedVideoView : NativeControlHost
{
    /// <summary>
    /// The dependency property that carries the <see cref="MediaPlayer"/> onto this control. Bound
    /// two-way so XAML data binding works the same way the official VideoView exposes it.
    /// </summary>
    public static readonly DirectProperty<EmbeddedVideoView, MediaPlayer?> MediaPlayerProperty =
        AvaloniaProperty.RegisterDirect<EmbeddedVideoView, MediaPlayer?>(
            nameof(MediaPlayer),
            o => o.MediaPlayer,
            (o, v) => o.MediaPlayer = v,
            defaultBindingMode: BindingMode.TwoWay);

    private MediaPlayer? _mediaPlayer;
    private IPlatformHandle? _nativeHandle;

    /// <summary>
    /// Gets or sets the LibVLC <see cref="MediaPlayer"/> rendered by this control. Assigning a player
    /// attaches it to the native host (once the host exists); assigning a different player detaches the
    /// old one first. The coordinator owns the player's lifecycle, so this control never disposes it.
    /// </summary>
    public MediaPlayer? MediaPlayer
    {
        get => _mediaPlayer;
        set
        {
            var old = _mediaPlayer;
            if (SetAndRaise(MediaPlayerProperty, ref _mediaPlayer, value))
            {
                if (old is not null)
                    DetachPlayer(old);
                // Only attach once the host has a native handle; if the player was set before the
                // control attached to the tree, attach when CreateNativeControlCore runs instead.
                if (value is not null && _nativeHandle is not null)
                    AttachPlayer(value, _nativeHandle!);
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Called by Avalonia when this control attaches to the visual tree and allocates its native
    /// host. Returning the host handle lets the <see cref="MediaPlayer"/> render into a child of the
    /// Avalonia surface. If a player was already assigned, attach it immediately.
    /// </remarks>
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        // base returns null only when the platform cannot allocate a native host (e.g. headless CI);
        // on Windows with a GPU it always returns a valid handle. The null-forgiving operator keeps
        // the override's return type matching the base (non-nullable) signature.
        _nativeHandle = base.CreateNativeControlCore(parent);
        if (_mediaPlayer is not null && _nativeHandle is not null)
            AttachPlayer(_mediaPlayer, _nativeHandle);
        return _nativeHandle!;
    }

    /// <inheritdoc/>
    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        if (_mediaPlayer is not null)
            DetachPlayer(_mediaPlayer);
        _nativeHandle = null;
        base.DestroyNativeControlCore(control);
    }

    /// <summary>
    /// Points the media player's native output at the Avalonia-allocated handle so LibVLC renders
    /// into a child window of the host. The handle type depends on the platform; <see cref="IPlatformHandle"/>
    /// exposes it uniformly, so cast by OS.
    /// </summary>
    private static void AttachPlayer(MediaPlayer player, IPlatformHandle handle)
    {
        if (player.Hwnd != IntPtr.Zero)
            return; // Already embedded; avoid re-parenting on every attach attempt.
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            player.XWindow = (uint)handle.Handle;
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            player.Hwnd = handle.Handle;
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            player.NsObject = handle.Handle;
    }

    /// <summary>
    /// Detaches the player from the native host so it stops rendering into the (soon-to-be-destroyed)
    /// child window.
    /// </summary>
    private static void DetachPlayer(MediaPlayer player)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            player.XWindow = 0;
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            player.Hwnd = IntPtr.Zero;
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            player.NsObject = IntPtr.Zero;
    }
}

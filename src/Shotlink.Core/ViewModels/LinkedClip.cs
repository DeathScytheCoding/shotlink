namespace Shotlink.Core.ViewModels;

/// <summary>
/// A record identifying a clip linked to a shot, together with the file name
/// resolved at load time.
/// </summary>
public sealed record LinkedClip(Guid ClipId, string FileName);

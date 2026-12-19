namespace Shotlink.Core.ViewModels;

/// <summary>
/// A record identifying a clip linked to a shot, together with the file name
/// resolved at load time.
/// </summary>
/// <param name="ClipId">The linked file entry's id.</param>
/// <param name="FileName">The file name for display.</param>
/// <param name="IsMissing">True when the media file could not be found on disk (V1-04).</param>
/// <param name="IsAccessBlocked">True when the stored media root has not been approved.</param>
public sealed record LinkedClip(Guid ClipId, string FileName, bool IsMissing = false,
    bool IsAccessBlocked = false, bool IsAmbiguous = false)
{
    /// <summary>True for missing media, excluding locations that are merely awaiting approval.</summary>
    public bool IsActuallyMissing => IsMissing && !IsAccessBlocked && !IsAmbiguous;
}

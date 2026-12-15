namespace Shotlink.Core.Projects.Export;

/// <summary>
/// A format-neutral description of a single clip (a <see cref="Entities.FileEntry"/> linked to a
/// <see cref="Entities.Shot"/>) that a format exporter can render. It carries the shot→bin grouping
/// and per-clip ordering at the <see cref="ExportableShot"/> level, plus the resolved media
/// reference and metadata each exporter needs.
///
/// It deliberately contains no timeline or sequence concepts: the model only describes a named bin
/// and the external media references it points at, which is everything a Resolve bin (or any other
/// bin format) requires.
/// </summary>
public sealed class ExportableClip
{
    /// <summary>
    /// Gets the identity of the referenced <see cref="Entities.FileEntry"/> (the <c>ClipId</c> of
    /// the linking <see cref="Entities.ShotClip"/>).
    /// </summary>
    public Guid ClipId { get; init; }

    /// <summary>
    /// Gets the stored file name (including extension) of the referenced media.
    /// </summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>
    /// Gets the absolute path the media resolves to via <see cref="Entities.PathResolver"/>
    /// (relative hint expanded against the project root, or the stored absolute path).
    /// </summary>
    public string ResolvedPath { get; init; } = string.Empty;

    /// <summary>
    /// Gets a value indicating whether the referenced media could not be located on disk.
    /// </summary>
    public bool IsMissing { get; init; }

    /// <summary>Gets whether filesystem access was blocked pending explicit approval.</summary>
    public bool IsAccessBlocked { get; init; }

    /// <summary>Gets whether multiple approved media candidates require user choice.</summary>
    public bool IsAmbiguous { get; init; }

    /// <summary>Gets the media duration, or <c>null</c> when unknown.</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Gets the video width in pixels, or <c>null</c> when unknown.</summary>
    public int? Width { get; init; }

    /// <summary>Gets the video height in pixels, or <c>null</c> when unknown.</summary>
    public int? Height { get; init; }

    /// <summary>Gets the codec name, or <c>null</c> when unknown.</summary>
    public string? Codec { get; init; }

    /// <summary>Gets the file size in bytes.</summary>
    public long FileSize { get; init; }
}

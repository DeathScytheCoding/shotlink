using System.ComponentModel.DataAnnotations;

namespace Shotlink.Core.Entities;

/// <summary>
/// Represents a media file entry discovered or imported into the application.
/// Stores file-level metadata for video/audio assets.
/// </summary>
public class FileEntry
{
    /// <summary>
    /// Gets or sets the unique identifier for this file entry.
    /// </summary>
    [Key]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the file name including extension.
    /// </summary>
    [Required]
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full file system path to the file.
    /// </summary>
    [Required]
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the duration of the media, or null if unknown.
    /// </summary>
    public TimeSpan? Duration { get; set; }

    /// <summary>
    /// Gets or sets the video width in pixels, or null if unknown.
    /// </summary>
    public int? Width { get; set; }

    /// <summary>
    /// Gets or sets the video height in pixels, or null if unknown.
    /// </summary>
    public int? Height { get; set; }

    /// <summary>
    /// Gets or sets the codec used for the media, or null if unknown.
    /// </summary>
    public string? Codec { get; set; }

    /// <summary>
    /// Gets or sets the file size in bytes.
    /// </summary>
    public long FileSize { get; set; }

    /// <summary>
    /// Gets or sets the last modified timestamp in UTC.
    /// </summary>
    public DateTime LastModifiedUtc { get; set; }

    /// <summary>
    /// Gets the clips that reference this file entry.
    /// </summary>
    public ICollection<ShotClip> Clips { get; set; } = new List<ShotClip>();

    /// <summary>
    /// Initializes a new instance of the <see cref="FileEntry"/> class.
    /// </summary>
    public FileEntry()
    {
        Id = Guid.NewGuid();
    }
}

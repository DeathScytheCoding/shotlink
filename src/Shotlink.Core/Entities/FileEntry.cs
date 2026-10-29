using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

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
    /// Gets or sets an optional relative path hint used to locate this file when the
    /// absolute path is no longer valid (e.g. after a project is moved). Null means
    /// "use the absolute <see cref="FilePath"/>". Populated on Save As and on re-point.
    /// </summary>
    public string? RelativePathHint { get; set; }

    /// <summary>Gets or sets whether the referenced media file is currently unavailable.</summary>
    [NotMapped]
    public bool IsUnavailable { get; set; }
 
     /// <summary>
     /// Gets the clips that reference this file entry.
     /// </summary>
     public ICollection<ShotClip> Clips { get; set; } = new List<ShotClip>();
 
     /// <summary>
     /// Determines whether this file entry points to a clip that cannot be located relative to
     /// <paramref name="projectRoot"/>. A file is missing when it has a relative hint but the
     /// resolved path does not exist, or when it has no relative hint and its absolute path does
     /// not exist. Used to surface missing media during a relink scan.
     /// </summary>
     /// <param name="projectRoot">The project directory used as the base for relative hints.</param>
     public bool IsMissing(string? projectRoot)
     {
         if (!string.IsNullOrWhiteSpace(RelativePathHint))
         {
             // No usable project root means the relative hint cannot be resolved — treat the file
             // as missing rather than attempting Path.Combine(null, ...) and mis-reporting.
             if (string.IsNullOrWhiteSpace(projectRoot))
                 return true;

             var relativePath = Path.GetFullPath(Path.Combine(projectRoot!, RelativePathHint!));
             if (File.Exists(relativePath))
                 return false;

             // The relative hint resolves to a wrong/missing location (for example the project
             // moved but the media is still at the stored absolute path). Fall back to the
             // absolute path before concluding the entry is missing, so the media is not hidden
             // from a metadata refresh.
             return !File.Exists(FilePath);
         }

         return !File.Exists(FilePath);
     }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileEntry"/> class.
    /// </summary>
    public FileEntry()
    {
        Id = Guid.NewGuid();
    }
}

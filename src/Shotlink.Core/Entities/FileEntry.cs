using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Shotlink.Core.Entities;

/// <summary>
/// Represents a media file entry discovered or imported into the application.
/// Stores file-level metadata for video/audio assets.
/// </summary>
public class FileEntry : INotifyPropertyChanged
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

    private bool _isLinked;

    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Gets or sets whether this media file is linked to at least one shot. Not persisted; derived
    /// from the project's shot links and kept current by the folder browser (V1-29).
    /// </summary>
    [NotMapped]
    public bool IsLinked
    {
        get => _isLinked;
        set
        {
            if (_isLinked == value) return;
            _isLinked = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLinked)));
        }
    }

    /// <summary>Gets or sets whether the referenced media file is currently unavailable.</summary>
    [NotMapped]
    public bool IsUnavailable { get; set; }
 
     /// <summary>
     /// Gets the clips that reference this file entry.
     /// </summary>
     public ICollection<ShotClip> Clips { get; set; } = new List<ShotClip>();
 
     /// <summary>
     /// Determines whether this file entry points to a clip that cannot be located. A file is
     /// missing when neither its relative hint (resolved against <paramref name="projectRoot"/>,
     /// when present) nor its stored absolute <see cref="FilePath"/> points to an existing file.
     /// The absolute path is always used as a fallback, so an unsaved session with no project root
     /// still finds media that exists at its stored absolute path. Used to surface missing media
     /// during a relink scan.
     /// </summary>
     /// <param name="projectRoot">The project directory used as the base for relative hints.</param>
     public bool IsMissing(string? projectRoot)
     {
         if (!string.IsNullOrWhiteSpace(RelativePathHint))
         {
             var relativePath = projectRoot is { } root
                 ? Path.GetFullPath(Path.Combine(root, RelativePathHint!))
                 : null;

             // If a relative hint resolves to a location that exists, the media is present.
             if (relativePath is { } resolved && File.Exists(resolved))
                 return false;

             // No usable project root (an unsaved session with no project root) or a relative hint
             // that points to a wrong/missing location (for example the project moved but the media
             // is still at the stored absolute path). Either way, fall back to the absolute
             // <see cref="FilePath"/> before concluding the entry is missing, so the media is not
             // hidden from a metadata refresh.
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

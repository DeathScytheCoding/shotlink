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

    internal bool MatchesFileFingerprint(long fileSize, DateTime lastModifiedUtc) =>
        FileSize == fileSize && LastModifiedUtc == lastModifiedUtc;

    internal void ClearProbeMetadata()
    {
        Duration = null;
        Width = null;
        Height = null;
        Codec = null;
    }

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

    /// <summary>Gets or sets whether media is unavailable because its root has not been approved.</summary>
    [NotMapped]
    public bool IsAccessBlocked { get; set; }

    /// <summary>Gets or sets whether multiple approved media candidates require a user choice.</summary>
    [NotMapped]
    public bool IsAmbiguous { get; set; }

    /// <summary>Gets whether media is missing after excluding paths that await approval.</summary>
    [NotMapped]
    public bool IsActuallyMissing => IsUnavailable && !IsAccessBlocked && !IsAmbiguous;

    /// <summary>Indicates that displayed metadata is retained from an earlier probe after a failed refresh.</summary>
    [NotMapped]
    public bool IsMetadataStale { get; set; }

    /// <summary>Transient result flag for the most recent metadata scan.</summary>
    [NotMapped]
    public bool MetadataMeasuredSuccessfully { get; set; }
 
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
        => IsMissing(projectRoot, new Projects.PathResolver());

     internal bool IsMissing(string? projectRoot, Projects.PathResolver resolver)
     {
        var resolution = resolver.Resolve(this, projectRoot);
        IsAccessBlocked = resolution.IsAccessBlocked;
        IsAmbiguous = resolution.IsAmbiguous;
        IsUnavailable = !resolution.Exists;
        return !resolution.Exists;
     }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileEntry"/> class.
    /// </summary>
    public FileEntry()
    {
        Id = Guid.NewGuid();
    }
}

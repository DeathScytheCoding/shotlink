namespace Shotlink.Core.Models;

/// <summary>
/// Represents a single video shot file.
/// This is a placeholder model for future implementation.
/// </summary>
public class Shot
{
    /// <summary>
    /// Gets or sets the unique identifier for the shot.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the file path to the video footage.
    /// </summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the name of the shot (derived from filename or shot list).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the shot list entry this footage corresponds to.
    /// Null when not yet organized.
    /// </summary>
    public string? ShotListEntry { get; set; }

    /// <summary>
    /// Gets or sets the duration of the video clip in seconds.
    /// </summary>
    public double Duration { get; set; }

    /// <summary>
    /// Gets or sets the date and time the footage was recorded.
    /// </summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>
    /// Gets or sets any notes or metadata about this shot.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="Shot"/> class.
    /// </summary>
    public Shot()
    {
        Id = Guid.NewGuid();
    }
}

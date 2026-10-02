using System.ComponentModel.DataAnnotations;

namespace Shotlink.Core.Entities;

/// <summary>
/// Represents a shot in the production — the top-level organizational unit for clips.
/// </summary>
public class Shot
{
    /// <summary>
    /// Gets or sets the unique identifier for this shot.
    /// </summary>
    [Key]
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the shot.
    /// </summary>
    [Required]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets optional notes about this shot.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Gets or sets the current status of this shot.
    /// </summary>
    public ShotStatus Status { get; set; }

    /// <summary>
    /// Gets or sets the date and time this shot was created.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Gets the clips associated with this shot.
    /// </summary>
    public ICollection<ShotClip> Clips { get; set; } = new List<ShotClip>();

    /// <summary>
    /// Initializes a new instance of the <see cref="Shot"/> class.
    /// </summary>
    public Shot()
    {
        Id = Guid.NewGuid();
        CreatedAt = DateTime.UtcNow;
    }
}

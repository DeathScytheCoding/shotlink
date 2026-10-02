using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Shotlink.Core.Entities;

/// <summary>
/// Represents the relationship between a Shot and a FileEntry.
/// Stores the ordering and per-clip notes for a shot's media clips.
/// </summary>
public class ShotClip
{
    /// <summary>
    /// Gets or sets the ID of the associated shot.
    /// </summary>
    [Key, Column(Order = 0)]
    public Guid ShotId { get; set; }

    /// <summary>
    /// Gets or sets the ID of the associated file entry (clip).
    /// </summary>
    [Key, Column(Order = 1)]
    public Guid ClipId { get; set; }

    /// <summary>
    /// Gets or sets the display order of this clip within its shot.
    /// </summary>
    public int Order { get; set; }

    /// <summary>
    /// Gets or sets an optional note for this specific clip.
    /// </summary>
    public string? Note { get; set; }

    /// <summary>
    /// Gets the associated shot.
    /// </summary>
    [ForeignKey(nameof(ShotId))]
    public Shot? Shot { get; set; }

    /// <summary>
    /// Gets the associated file entry.
    /// </summary>
    [ForeignKey(nameof(ClipId))]
    public FileEntry? FileEntry { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ShotClip"/> class.
    /// </summary>
    public ShotClip() { }
}

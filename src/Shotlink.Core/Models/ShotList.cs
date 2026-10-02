using System.Collections.ObjectModel;

namespace Shotlink.Core.Models;

/// <summary>
/// Represents a collection of shots organized against a shot list.
/// This is a placeholder model for future implementation.
/// </summary>
public class ShotList
{
    /// <summary>
    /// Gets or sets the unique identifier for the shot list.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Gets or sets the name of the shot list (e.g., project or scene name).
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Gets the collection of shots organized against this shot list.
    /// </summary>
    public ObservableCollection<Shot> Shots { get; set; } = new();

    /// <summary>
    /// Gets or sets the path to the source shot list file.
    /// Null when the list is not backed by a file.
    /// </summary>
    public string? SourceFilePath { get; set; }

    /// <summary>
    /// Gets or sets the date and time the shot list was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ShotList"/> class.
    /// </summary>
    public ShotList()
    {
        Id = Guid.NewGuid();
        CreatedAt = DateTimeOffset.Now;
    }
}

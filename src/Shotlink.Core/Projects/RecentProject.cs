namespace Shotlink.Core.Projects;

/// <summary>
/// A single entry in the recent-project history. Persisted app-wide (never inside a project file)
/// so the user can reopen a recently used project after a restart.
/// </summary>
public sealed class RecentProject
{
    /// <summary>
    /// Gets or sets the project's unique identifier.
    /// </summary>
    public Guid ProjectId { get; init; }

    /// <summary>
    /// Gets or sets the project's display name.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets the absolute path to the project's <c>.shotlink</c> file.
    /// </summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>
    /// Gets or sets the last time the project was opened or created, in UTC.
    /// </summary>
    public DateTime LastOpenedUtc { get; init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RecentProject"/> class.
    /// </summary>
    public RecentProject(Guid projectId, string name, string path, DateTime lastOpenedUtc)
    {
        ProjectId = projectId;
        Name = name;
        Path = path;
        LastOpenedUtc = lastOpenedUtc;
    }
}

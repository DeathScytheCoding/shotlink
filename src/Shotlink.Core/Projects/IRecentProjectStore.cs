namespace Shotlink.Core.Projects;

/// <summary>
/// App-wide store of recently used projects. Persists across restarts so the last-active project
/// can be reopened. This is application state and must never live inside a <c>.shotlink</c> file.
/// </summary>
public interface IRecentProjectStore
{
    /// <summary>
    /// Returns the stored recent projects, most-recent first.
    /// </summary>
    Task<IReadOnlyList<RecentProject>> GetAsync();

    /// <summary>
    /// Records that <paramref name="path"/> (identified by <paramref name="projectId"/>) was opened
    /// or created, moving it to the top of the list. Duplicate paths collapse into one entry.
    /// </summary>
    Task AddAsync(Guid projectId, string name, string path);

    /// <summary>
    /// Removes the entry for <paramref name="projectId"/> if present.
    /// </summary>
    Task RemoveAsync(Guid projectId);

    /// <summary>
    /// Clears all recent-project history.
    /// </summary>
    Task ClearAsync();
}

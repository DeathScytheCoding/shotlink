namespace Shotlink.Core.Projects;

/// <summary>
/// Owns the active project session and coordinates the project lifecycle: create, open, close,
/// save, save-as, and recent-history management. Lives in Core (no Avalonia dependency) so the UI
/// layer remains a thin shell over this service.
/// </summary>
public interface IProjectService
{
    /// <summary>
    /// Raised whenever the active project changes (including when it becomes <c>null</c>).
    /// The UI subscribes to react to active-project identity and dirty-state changes.
    /// </summary>
    event Action<IProjectSession?> ProjectChanged;

    /// <summary>
    /// Raised whenever the active project's dirty flag changes. The UI subscribes to toggle
    /// commands such as Save based on whether there are unsaved changes.
    /// </summary>
    event Action DirtyChanged;

    /// <summary>
    /// Gets the currently active project session, or <c>null</c> when no project is open.
    /// </summary>
    IProjectSession? ActiveProject { get; }

    /// <summary>
    /// Creates a new, empty project at the given directory (or the default location when
    /// <paramref name="directory"/> is null/empty) and opens it.
    /// </summary>
    Task<IProjectResult> CreateAsync(string? name, string? directory);

    /// <summary>
    /// Opens an existing project from a <c>.shotlink</c> file path. A legacy project remains
    /// pending until upgraded. On failure, the previous project remains active.
    /// </summary>
    Task<IProjectResult> OpenAsync(string path);

    /// <summary>
    /// Returns media folder paths recorded in the active project, derived from database values only.
    /// This method must not test whether the folders or files exist.
    /// </summary>
    Task<IReadOnlyList<string>> GetStoredMediaRootsAsync(IProjectSession? session = null);

    /// <summary>
    /// Upgrades the pending legacy project, or the active project, in place. After migrations
    /// and the manifest update succeed, activates the upgraded session with its ID and path intact.
    /// </summary>
    Task<IProjectResult> UpgradeAsync();

    /// <summary>
    /// Discards a pending legacy project when the user cancels the upgrade.
    /// </summary>
    void RevertToPrevious();

    /// <summary>
    /// Closes the active project and clears recent history. Leaves the app with no project open.
    /// </summary>
    Task CloseAsync();

    /// <summary>
    /// Marks the active project as not dirty. When the active project has never been saved, this is
    /// a no-op error — the user must Save As first.
    /// </summary>
    Task<IProjectResult> SaveAsync();

    /// <summary>
    /// Creates an independent copy of the active project at <paramref name="newPath"/> and switches
    /// the active session to the copy. The original project is left unchanged.
    /// </summary>
    Task<IProjectResult> SaveAsAsync(string newPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates an independent copy of the active project in a temp directory and switches to it.
    /// Used by the app's temporary/autosave copy.
    /// </summary>
    Task<IProjectResult> SaveAsTempAsync();

    /// <summary>
    /// Returns the recent-project history, most-recent first.
    /// </summary>
    Task<IReadOnlyList<RecentProject>> LoadRecentAsync();

    /// <summary>
    /// Removes a project from the recent history.
    /// </summary>
    Task RemoveRecentAsync(Guid projectId);

    /// <summary>
    /// Clears all recent-project history.
    /// </summary>
    Task ClearRecentAsync();

    /// <summary>
    /// Marks the currently active project as dirty. No-op when no project is open. Raises
    /// <see cref="DirtyChanged"/> when the dirty flag actually flips.
    /// </summary>
    void MarkDirty();
}

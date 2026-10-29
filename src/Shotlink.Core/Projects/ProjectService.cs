using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Core-only implementation of <see cref="IProjectService"/>. Owns the active project session and
/// coordinates the project lifecycle: create, open, close, save, save-as, and recent-history
/// management. All database work uses short-lived <see cref="ProductionContext"/> instances created
/// from each session's <see cref="IProjectSession.Options"/>; no context is shared across operations.
/// </summary>
public sealed class ProjectService : IProjectService
{
    private readonly IRecentProjectStore _recentStore;
    private readonly ILogger<ProjectService> _logger;
    private readonly ProjectExporter _exporter;
    private readonly PathResolver _pathResolver;

    private IProjectSession? _activeProject;
    private bool _isSwitching;
    private IProjectSession? _previousProject;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectService"/> class.
    /// </summary>
    public ProjectService(
        IRecentProjectStore recentStore,
        ILogger<ProjectService> logger,
        ProjectExporter exporter,
        PathResolver pathResolver)
    {
        _recentStore = recentStore;
        _logger = logger;
        _exporter = exporter;
        _pathResolver = pathResolver;
    }

    /// <inheritdoc />
    public event Action<IProjectSession?>? ProjectChanged;

    /// <inheritdoc />
    public event Action? DirtyChanged;

    /// <inheritdoc />
    public IProjectSession? ActiveProject => _activeProject;

    /// <summary>
    /// Gets a value indicating whether a project-switch operation is in progress. While true, the UI
    /// should disable project commands and keep the previous project loadable.
    /// </summary>
    public bool IsSwitching => _isSwitching;

    /// <inheritdoc />
    public async Task<IProjectResult> CreateAsync(string? name, string? directory)
    {
        name = string.IsNullOrWhiteSpace(name) ? "New Project" : name.Trim();

        if (string.IsNullOrWhiteSpace(directory))
            return IProjectResult.Fail("Choose a folder for the new project.");

        try
        {
            Directory.CreateDirectory(directory);
            var fileName = SanitizeFileName(name) + ".shotlink";
            var path = Path.GetFullPath(Path.Combine(directory, fileName));

            if (File.Exists(path))
                return IProjectResult.Fail("A project with that name already exists at the chosen location.");

            var options = BuildOptions(path);
            var projectId = Guid.NewGuid();

            await using (var seed = new ProductionContext(options))
            {
                // Establish schema + migration history on the brand-new file.
                await seed.Database.MigrateAsync();
                await seed.SaveChangesAsync();
            }

            // Stamp the project-file manifest (id, name, timestamps, source-path hint, relative
            // root) so the file is self-describing and its clips can be located after a move.
            // Stamp directly on the freshly created file rather than CopyAndStamp(path, path): a
            // self-overlapping VACUUM INTO would delete the source before writing the destination,
            // leaving an empty store with no manifest (D14 legacy detection would then misfire).
            _exporter.StampManifest(path, projectId, DisplayName(path));

            var session = new ProjectSession(projectId, path, DisplayName(path), options);
            await _recentStore.AddAsync(projectId, session.Name, path);
            SetActive(session);

            return IProjectResult.Ok(session, $"Created project '{session.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create project in {Directory}.", directory);
            return IProjectResult.Fail($"Could not create project: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public async Task<IProjectResult> OpenAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return IProjectResult.Fail("No project path was provided.");

        path = Path.GetFullPath(path);

        if (!File.Exists(path))
            return IProjectResult.Fail($"Project file not found: {path}");

        try
        {
            var options = BuildOptions(path);
            var projectId = Guid.NewGuid();

            var isLegacyStore = false;

            await using (var open = new ProductionContext(options))
            {
                // Open the store WITHOUT applying pending migrations. Legacy stores carry schema
                // this build can upgrade, but we must not alter the file until the user accepts the
                // upgrade — a declined upgrade should keep the store compatible with older Shotlink.
                // Reading a baseline table validates the file is a usable SQLite store (a corrupt
                // or non-SQLite file throws here, which we surface); pending migrations run on
                // UpgradeAsync instead.
                await open.Shots.AsNoTracking().AnyAsync();
            }

            // D14: detect a store whose manifest declares an older format version (or has no
            // manifest yet). Flag it so the UI can show the informational warning. This is advisory
            // only — the project still opens.
            isLegacyStore = _exporter.DetectLegacyProject(path);

            // Reject files whose manifest format version this app cannot read.
            _exporter.ValidateFormatVersion(path);

            var session = new ProjectSession(projectId, path, DisplayName(path), options);

            // Remember the previously active project so a cancelled legacy-store open can revert.
            if (_activeProject is not null && !ReferenceEquals(_activeProject, session))
                _previousProject = _activeProject;

            await _recentStore.AddAsync(projectId, session.Name, path);
            SetActive(session);

            return isLegacyStore
                ? IProjectResult.OkLegacy(session, $"Opened project '{session.Name}'.")
                : IProjectResult.Ok(session, $"Opened project '{session.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open project {Path}.", path);
            // Do NOT switch away from the current project on failure.
            return IProjectResult.Fail($"Could not open project: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public async Task<IProjectResult> UpgradeAsync()
    {
        if (_activeProject is null)
            return IProjectResult.Fail("No project is open.");

        var path = _activeProject.ProjectPath!;

        try
        {
            // StampManifest re-applies pending migrations and rewrites the manifest at the current
            // format version, making the file self-describing for this app. The project stays open and
            // its identity (ProjectId/path) is preserved; only the on-disk store is upgraded.
            _exporter.StampManifest(path, _activeProject.ProjectId, _activeProject.Name);

            // The upgrade rewrites the file; clear the dirty flag so the freshly-migrated store is not
            // reported as having unsaved changes.
            _activeProject.ClearDirty();

            return IProjectResult.Ok(_activeProject, $"Upgraded project '{_activeProject.Name}' to the current format.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upgrade project {Path}.", path);
            return IProjectResult.Fail($"Could not upgrade project: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public async Task CloseAsync()
    {
        _activeProject = null;
        _isSwitching = false;
        await _recentStore.ClearAsync();
        ProjectChanged?.Invoke(null);
    }

    /// <inheritdoc />
    public Task<IProjectResult> SaveAsync()
    {
        if (_activeProject is null)
            return Task.FromResult(IProjectResult.Fail("No project is open."));

        if (_activeProject.IsUnsaved)
            return Task.FromResult(IProjectResult.Fail("This project has not been saved yet. Use Save Project As."));

        // Per-op persistence (D10) already committed every mutation, so there is nothing more to write.
        _activeProject.ClearDirty();
        return Task.FromResult(IProjectResult.Ok(_activeProject, "Project saved."));
    }

    /// <inheritdoc />
    public async Task<IProjectResult> SaveAsAsync(string newPath)
    {
        if (_activeProject is null)
            return IProjectResult.Fail("No project is open.");

        if (string.IsNullOrWhiteSpace(newPath))
            return IProjectResult.Fail("Choose a location for the saved project.");

        newPath = Path.GetFullPath(newPath);

        if (string.Equals(_activeProject.ProjectPath, newPath, StringComparison.OrdinalIgnoreCase))
            return await SaveAsync();

        try
        {
            // SQLite online backup (VACUUM INTO): produces a coherent copy of the open WAL database
            // without copy-and-overwrite races. The exporter also stamps a fresh manifest (new
            // source-path hint and relative root) so the copy is self-contained.
            if (!_exporter.CopyAndStamp(
                    _activeProject.ProjectPath!,
                    newPath,
                    _activeProject.ProjectId,
                    DisplayName(newPath)))
            {
                return IProjectResult.Fail("Could not save project: the file could not be copied.");
            }

            var options = BuildOptions(newPath);
            var session = new ProjectSession(_activeProject.ProjectId, newPath, DisplayName(newPath), options);

            await _recentStore.AddAsync(session.ProjectId, session.Name, newPath);
            SetActive(session);

            return IProjectResult.Ok(session, $"Saved project as '{session.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to Save As to {Path}.", newPath);
            // Keep the previous project active on failure.
            return IProjectResult.Fail($"Could not save project: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public async Task<IProjectResult> SaveAsTempAsync()
    {
        if (_activeProject is null)
            return IProjectResult.Fail("No project is open.");

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "Shotlink", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, "autosave.shotlink");

            if (!_exporter.CopyAndStamp(
                    _activeProject.ProjectPath!,
                    tempPath,
                    _activeProject.ProjectId,
                    DisplayName(tempPath)))
            {
                return IProjectResult.Fail("Could not save a temporary copy: the file could not be copied.");
            }

            var options = BuildOptions(tempPath);
            var session = new ProjectSession(_activeProject.ProjectId, tempPath, DisplayName(tempPath), options);
            SetActive(session);

            return IProjectResult.Ok(session, "Saved a temporary copy of the project.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to Save As to a temporary copy.");
            return IProjectResult.Fail($"Could not save a temporary copy: {ex.Message}", ex);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RecentProject>> LoadRecentAsync()
    {
        try
        {
            return await _recentStore.GetAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load recent project history.");
            return Array.Empty<RecentProject>();
        }
    }

    /// <inheritdoc />
    public async Task RemoveRecentAsync(Guid projectId)
    {
        await _recentStore.RemoveAsync(projectId);
    }

    /// <inheritdoc />
    public async Task ClearRecentAsync()
    {
        await _recentStore.ClearAsync();
    }

    /// <inheritdoc />
    public void MarkDirty(Guid projectId)
    {
        if (_activeProject is not null && _activeProject.ProjectId == projectId)
        {
            var wasDirty = _activeProject.IsDirty;
            _activeProject.MarkDirty();
            if (_activeProject.IsDirty != wasDirty)
                DirtyChanged?.Invoke();
        }
    }

    /// <inheritdoc />
    public void MarkDirty()
    {
        if (_activeProject is null)
            return;

        var wasDirty = _activeProject.IsDirty;
        _activeProject.MarkDirty();
        if (_activeProject.IsDirty != wasDirty)
            DirtyChanged?.Invoke();
    }

    /// <summary>
    /// Sets the active project without opening a store. Primarily used for recovery and tests.
    /// </summary>
    internal void SetActive(IProjectSession session)
    {
        _activeProject = session;
        _isSwitching = false;
        ProjectChanged?.Invoke(session);
    }

    /// <summary>
    /// Reverts to the previously active project. Used when the user cancels opening a legacy
    /// project after the D14 informational warning. A no-op when there is no prior project.
    /// </summary>
    public void RevertToPrevious()
    {
        if (_previousProject is null)
            return;

        _activeProject = _previousProject;
        _isSwitching = false;
        _previousProject = null;
        ProjectChanged?.Invoke(_activeProject);
    }

    private static DbContextOptions<ProductionContext> BuildOptions(string path)
    {
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={path}");
        return builder.Options;
    }

    private static string DisplayName(string path) =>
        Path.GetFileNameWithoutExtension(path);

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        return name.Trim('.', ' ');
    }
}

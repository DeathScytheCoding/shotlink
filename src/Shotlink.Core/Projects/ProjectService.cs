using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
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
    public const long MaxProjectFileBytes = 512L * 1024 * 1024;
    private readonly IRecentProjectStore _recentStore;
    private readonly ILogger<ProjectService> _logger;
    private readonly ProjectExporter _exporter;
    private readonly PathResolver _pathResolver;

    private IProjectSession? _activeProject;
    private bool _isSwitching;
    private IProjectSession? _pendingUpgrade;
    private long _transitionVersion;
    private readonly object _transitionGate = new();

    private long BeginTransition(bool clearPending = true)
    {
        lock (_transitionGate)
        {
            if (clearPending) _pendingUpgrade = null;
            return ++_transitionVersion;
        }
    }

    private bool TryActivate(long version, IProjectSession session, bool isSaveAs = false)
    {
        lock (_transitionGate)
        {
            if (_transitionVersion != version) return false;
            SetActive(session, isSaveAs);
            return true;
        }
    }

    private bool TrySetPendingUpgrade(long version, IProjectSession session)
    {
        lock (_transitionGate)
        {
            if (_transitionVersion != version) return false;
            _pendingUpgrade = session;
            return true;
        }
    }
    private static IProjectResult Superseded() => IProjectResult.Fail("The project operation was superseded by another project change.");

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
        var transition = BeginTransition();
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
            if (!TryActivate(transition, session))
                return Superseded();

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
        var transition = BeginTransition(clearPending: true);
        if (string.IsNullOrWhiteSpace(path))
            return IProjectResult.Fail("No project path was provided.");

        try
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(path))
                return IProjectResult.Fail($"Project file not found: {path}");
            if (new FileInfo(path).Length > MaxProjectFileBytes)
                return IProjectResult.Fail($"Project files larger than {MaxProjectFileBytes / (1024 * 1024):N0} MiB are not supported.");

            var options = BuildOptions(path);
            var inspectionOptions = BuildReadOnlyOptions(path);
            ShotlinkProjectManifest? manifest;

            await using (var open = new ProductionContext(inspectionOptions))
            {
                // Open the store WITHOUT applying pending migrations. Legacy stores carry schema
                // this build can upgrade, but we must not alter the file until the user accepts the
                // upgrade — a declined upgrade should keep the store compatible with older Shotlink.
                // Reading a baseline table validates the file is a usable SQLite store (a corrupt
                // or non-SQLite file throws here, which we surface); pending migrations run on
                // UpgradeAsync instead.
                await open.Shots.AsNoTracking().AnyAsync();
                manifest = ProjectExporter.ReadValidatedManifest(open);
                await ValidateInspectionSchemaAsync(open, manifest);
            }

            var isLegacyStore = manifest is null || manifest.FormatVersion < ShotlinkProjectManifest.CurrentFormatVersion;
            var projectId = manifest?.ProjectId ?? Guid.NewGuid();
            var session = new ProjectSession(projectId, path, DisplayName(path), options);

            // The shot list queries the current schema as soon as the project is activated.
            // Keep a legacy project pending until the user accepts and migrations finish.
            if (isLegacyStore)
            {
                if (!TrySetPendingUpgrade(transition, session))
                    return Superseded();
                return IProjectResult.OkLegacy(session, $"Project '{session.Name}' requires an upgrade.");
            }

            await _recentStore.AddAsync(projectId, session.Name, path);
            if (!TryActivate(transition, session))
                return Superseded();

            return IProjectResult.Ok(session, $"Opened project '{session.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open project {Path}.", path);
            // Do NOT switch away from the current project on failure.
            return IProjectResult.Fail($"Could not open project: {ex.Message}", ex);
        }
    }

    private static async Task ValidateInspectionSchemaAsync(ProductionContext context,
        ShotlinkProjectManifest? manifest)
    {
        var known = context.Database.GetMigrations().ToArray();
        var applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
        if (applied.Length == 0 || applied.Length > known.Length
            || !applied.SequenceEqual(known.Take(applied.Length), StringComparer.Ordinal))
            throw new InvalidDataException("The project migration history is missing or incompatible.");

        var current = manifest?.FormatVersion == ShotlinkProjectManifest.CurrentFormatVersion;
        if (current && applied.Length != known.Length)
            throw new InvalidDataException("The project declares a current format with an incomplete schema.");

        var connection = context.Database.GetDbConnection();
        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
            await connection.OpenAsync();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Shots', 'FileEntries', 'ShotClips');";
            if (Convert.ToInt32(await command.ExecuteScalarAsync()) != 3)
                throw new InvalidDataException("The project is missing required shot or media tables.");
        }
        finally
        {
            if (!wasOpen)
                await connection.CloseAsync();
        }

        if (current)
        {
            // Materializing at most one row also validates the columns used by the current model.
            await context.Shots.AsNoTracking().Take(1).ToListAsync();
            await context.FileEntries.AsNoTracking().Take(1).ToListAsync();
            await context.ShotClips.AsNoTracking().Take(1).ToListAsync();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> GetStoredMediaRootsAsync(IProjectSession? project = null)
    {
        var session = project ?? _activeProject;
        if (session?.Options is null)
            return Array.Empty<string>();

        await using var context = new ProductionContext(session.Options);
        var locations = await context.FileEntries.AsNoTracking()
            .Select(entry => new { entry.FilePath, entry.RelativePathHint })
            .ToListAsync();

        var roots = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var location in locations)
        {
            AddParent(location.FilePath);
            if (!string.IsNullOrWhiteSpace(location.RelativePathHint)
                && !string.IsNullOrWhiteSpace(session.ProjectRoot))
            {
                try
                {
                    AddParent(Path.GetFullPath(Path.Combine(session.ProjectRoot!, location.RelativePathHint)));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    // Ignore malformed path strings here. Project inspection still leaves the row
                    // visible, and no filesystem probe is performed while building the review list.
                }
            }
        }

        return roots.OrderBy(root => root, OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal).ToArray();

        void AddParent(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return;
            try
            {
                var fullPath = Path.GetFullPath(path);
                var parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(parent))
                    roots.Add(parent);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Keep malformed stored references out of the picker without probing them.
            }
        }
    }

    /// <inheritdoc />
    public async Task<IProjectResult> UpgradeAsync()
    {
        long transition;
        IProjectSession? pending;
        IProjectSession? session;
        lock (_transitionGate)
        {
            transition = BeginTransition(clearPending: false);
            pending = _pendingUpgrade;
            session = pending ?? _activeProject;
        }
        if (session is null)
            return IProjectResult.Fail("No project is open.");

        var path = session.ProjectPath!;

        try
        {
            // Upgrade a staged snapshot. The prior file remains untouched until the new schema
            // and manifest validate; the exporter retains a recovery copy after promotion.
            if (!_exporter.UpgradeProject(path, session.ProjectId, session.Name))
            {
                var recovery = _exporter.RecoveryPath;
                return IProjectResult.Fail(recovery is null
                    ? "Could not upgrade the project. The original project remains available."
                    : $"Could not upgrade the project. Restore the original from '{recovery}'.");
            }

            // The upgrade rewrites the file; clear the dirty flag so the freshly-migrated store is not
            // reported as having unsaved changes.
            session.ClearDirty();

            if (pending is not null)
                await _recentStore.AddAsync(session.ProjectId, session.Name, path);
            if (!TryActivate(transition, session))
                return Superseded();

            var recoveryPath = _exporter.RecoveryPath;
            return IProjectResult.Ok(session, recoveryPath is null
                ? $"Upgraded project '{session.Name}' to the current format."
                : $"Upgraded project '{session.Name}' to the current format. The pre-upgrade recovery copy is '{recoveryPath}'.");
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
        lock (_transitionGate)
        {
            BeginTransition();
            if (_activeProject?.ProjectRoot is { } previousRoot)
                _pathResolver.AccessPolicy.Clear(previousRoot);
            _activeProject = null;
            _pendingUpgrade = null;
            _isSwitching = false;
            // Closed projects remain in history until explicitly cleared.
            ProjectChanged?.Invoke(null);
        }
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
    public async Task<IProjectResult> SaveAsAsync(string newPath, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return IProjectResult.Fail("Save As was cancelled.");
        IProjectSession? sessionToSave;
        long transition;
        lock (_transitionGate)
        {
            sessionToSave = _activeProject;
            if (sessionToSave is null)
                return IProjectResult.Fail("No project is open.");
            transition = BeginTransition();
        }

        if (string.IsNullOrWhiteSpace(newPath))
            return IProjectResult.Fail("Choose a location for the saved project.");

        newPath = Path.GetFullPath(newPath);

        if (string.Equals(sessionToSave.ProjectPath, newPath, StringComparison.OrdinalIgnoreCase))
            return await SaveAsync();

        try
        {
            // SQLite online backup (VACUUM INTO): produces a coherent copy of the open WAL database
            // without copy-and-overwrite races. The exporter also stamps a fresh manifest (new
            // source-path hint and relative root) so the copy is self-contained.
            if (!_exporter.CopyAndStamp(
                    sessionToSave.ProjectPath!,
                    newPath,
                    sessionToSave.ProjectId,
                    DisplayName(newPath), cancellationToken))
            {
                var recovery = _exporter.RecoveryPath;
                return IProjectResult.Fail(recovery is null
                    ? "Could not save project: the file could not be copied. The original project remains active."
                    : $"Could not save project. The original project remains active. The previous destination is at '{recovery}'.");
            }

            var options = BuildOptions(newPath);
            var session = new ProjectSession(sessionToSave.ProjectId, newPath, DisplayName(newPath), options);

            await _recentStore.AddAsync(session.ProjectId, session.Name, newPath);
            if (!TryActivate(transition, session, isSaveAs: true))
                return IProjectResult.Fail($"The copy was saved to '{newPath}', but another project change took place before it could be opened.");

            var retainedBackup = _exporter.RecoveryPath;
            return IProjectResult.Ok(session, retainedBackup is null
                ? $"Saved project as '{session.Name}'."
                : $"Saved project as '{session.Name}'. The previous destination was retained at '{retainedBackup}'.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return IProjectResult.Fail("Save As was cancelled. The original project remains active.");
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
        IProjectSession? sessionToSave;
        long transition;
        lock (_transitionGate)
        {
            sessionToSave = _activeProject;
            if (sessionToSave is null)
                return IProjectResult.Fail("No project is open.");
            transition = BeginTransition();
        }

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "Shotlink", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var tempPath = Path.Combine(dir, "autosave.shotlink");

            if (!_exporter.CopyAndStamp(
                    sessionToSave.ProjectPath!,
                    tempPath,
                    sessionToSave.ProjectId,
                    DisplayName(tempPath)))
            {
                return IProjectResult.Fail("Could not save a temporary copy: the file could not be copied.");
            }

            var options = BuildOptions(tempPath);
            var session = new ProjectSession(sessionToSave.ProjectId, tempPath, DisplayName(tempPath), options);
            if (!TryActivate(transition, session))
                return Superseded();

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
    internal void SetActive(IProjectSession session, bool isSaveAs = false)
    {
        // A same-directory Save As continues the active project using the same approval scope.
        // Opening or creating a project always ends the previous project's approvals.
        if (_activeProject?.ProjectRoot is { } previousRoot
            && !(isSaveAs && MediaPathAccessPolicy.SameScope(previousRoot, session.ProjectRoot)))
            _pathResolver.AccessPolicy.Clear(previousRoot);

        _activeProject = session;
        _pendingUpgrade = null;
        _isSwitching = false;
        ProjectChanged?.Invoke(session);
    }

    /// <summary>
    /// Discards a pending legacy project and leaves the current project active.
    /// </summary>
    public void RevertToPrevious()
    {
        BeginTransition(clearPending: true);
    }

    private static DbContextOptions<ProductionContext> BuildOptions(string path)
    {
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        };
        builder.UseSqlite(connection.ToString());
        return builder.Options;
    }

    private static DbContextOptions<ProductionContext> BuildReadOnlyOptions(string path)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        };
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite(connection.ToString());
        return builder.Options;
    }

    private static string DisplayName(string path) =>
        Path.GetFileNameWithoutExtension(path);

    private static string SanitizeFileName(string name)
        => WindowsFileName.Sanitize(name);
}

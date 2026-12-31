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
public sealed class ProjectService : IProjectService, IDisposable
{
    public const long MaxProjectFileBytes = 512L * 1024 * 1024;
    private readonly IRecentProjectStore _recentStore;
    private readonly ILogger<ProjectService> _logger;
    private readonly ProjectExporter _exporter;
    private readonly PathResolver _pathResolver;

    private IProjectSession? _activeProject;
    private FileStream? _activeFile;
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

    private bool TryActivate(long version, IProjectSession session, bool isSaveAs = false, FileStream? activeFile = null)
    {
        lock (_transitionGate)
        {
            if (_transitionVersion != version) return false;
            var previousFile = _activeFile;
            _activeFile = activeFile;
            previousFile?.Dispose();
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

            // The exporter applies the schema and stamps the manifest (id, name, timestamps,
            // source-path hint, relative root) before the file appears at its final path.
            await Task.Run(() => _exporter.CreateProject(path, projectId, DisplayName(path)));

            var session = new ProjectSession(projectId, path, DisplayName(path), options);
            await _recentStore.AddAsync(projectId, session.Name, path);
            FileStream? openedFile = HoldProjectFile(path);
            try
            {
                if (!TryActivate(transition, session, activeFile: openedFile))
                    return Superseded();
                openedFile = null;
            }
            finally
            {
                openedFile?.Dispose();
            }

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

        FileStream? activeFile = null;
        try
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(path))
                return IProjectResult.Fail($"Project file not found: {path}");
            if (new FileInfo(path).Length > MaxProjectFileBytes)
                return IProjectResult.Fail($"Project files larger than {MaxProjectFileBytes / (1024 * 1024):N0} MiB are not supported.");

            activeFile = HoldProjectFile(path);
            var options = BuildOptions(path);
            var manifest = await Task.Run(() => InspectProjectAsync(path));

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
            if (!TryActivate(transition, session, activeFile: activeFile))
                return Superseded();
            activeFile = null;

            return IProjectResult.Ok(session, $"Opened project '{session.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open project {Path}.", path);
            // Do NOT switch away from the current project on failure.
            return IProjectResult.Fail($"Could not open project: {ex.Message}", ex);
        }
        finally
        {
            activeFile?.Dispose();
        }
    }

    // The handle shares SQLite reads and writes, but Windows denies rename and replacement
    // until every Shotlink window using this project has released its handle.
    private static FileStream HoldProjectFile(string path) =>
        File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

    private static async Task<ShotlinkProjectManifest?> InspectProjectAsync(string path)
    {
        await using var context = new ProductionContext(BuildReadOnlyOptions(path));
        await ValidateSchemaObjectsAsync(context);
        var manifest = ProjectExporter.ReadValidatedManifest(context);
        await ValidateInspectionSchemaAsync(context, manifest);
        return manifest;
    }

    private static async Task ValidateSchemaObjectsAsync(ProductionContext context)
    {
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT name FROM sqlite_schema
                WHERE NOT (
                    (type = 'table' AND name IN ('Shots', 'FileEntries', 'ShotClips',
                        'ProjectManifests', '__EFMigrationsHistory', '__EFMigrationsLock')
                        AND ltrim(sql) NOT LIKE 'CREATE VIRTUAL%')
                    OR (type = 'index' AND (sql IS NULL OR name = 'IX_ShotClips_ClipId'))
                )
                LIMIT 1;
                """;
            if (await command.ExecuteScalarAsync() is not null)
                throw new InvalidDataException("The project contains an unsupported database schema object.");
        }
        finally
        {
            await connection.CloseAsync();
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
            command.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name IN ('Shots', 'FileEntries', 'ShotClips');";
            if (Convert.ToInt32(await command.ExecuteScalarAsync()) != 3)
                throw new InvalidDataException("The project is missing required shot or media tables.");

            command.CommandText = """
                SELECT 1 FROM ShotClips
                LEFT JOIN Shots ON Shots.Id = ShotClips.ShotId
                LEFT JOIN FileEntries ON FileEntries.Id = ShotClips.ClipId
                WHERE Shots.Id IS NULL OR FileEntries.Id IS NULL
                LIMIT 1;
                """;
            if (await command.ExecuteScalarAsync() is not null)
                throw new InvalidDataException("The project contains broken shot-to-media links.");
        }
        finally
        {
            if (!wasOpen)
                await connection.CloseAsync();
        }

        if (current)
        {
            await ValidateRowsAsync(context.Shots);
            await ValidateRowsAsync(context.FileEntries);
            await ValidateRowsAsync(context.ShotClips);
        }
    }

    private static async Task ValidateRowsAsync<TEntity>(DbSet<TEntity> rows) where TEntity : class
    {
        await foreach (var _ in rows.AsNoTracking().AsAsyncEnumerable()) { }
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
            await Task.Run(() => InspectProjectAsync(path));
            var upgrade = await Task.Run(() => _exporter.Upgrade(path, session.ProjectId, session.Name));
            var recovery = upgrade.RecoveryPath;
            if (!upgrade.Success)
            {
                return IProjectResult.Fail(recovery is null
                    ? $"Could not upgrade the project. {upgrade.Failure ?? "The original project remains available."}"
                    : $"Could not upgrade the project. Restore the original from '{recovery}'.");
            }

            // The upgrade rewrites the file; clear the dirty flag so the freshly-migrated store is not
            // reported as having unsaved changes.
            session.ClearDirty();

            if (pending is not null)
                await _recentStore.AddAsync(session.ProjectId, session.Name, path);
            var recoveryNote = recovery is null ? string.Empty : $" The pre-upgrade recovery copy is '{recovery}'.";
            FileStream? upgradedFile = HoldProjectFile(path);
            try
            {
                if (!TryActivate(transition, session, activeFile: upgradedFile))
                    return IProjectResult.Fail($"Upgraded project '{session.Name}', but another project change took place before it could be opened.{recoveryNote}");
                upgradedFile = null;
            }
            finally
            {
                upgradedFile?.Dispose();
            }

            return IProjectResult.Ok(session,
                $"Upgraded project '{session.Name}' to the current format.{recoveryNote}");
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
            _activeFile?.Dispose();
            _activeFile = null;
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
            // Large projects take seconds to copy, so keep the work off the caller's (UI) thread.
            var copy = await Task.Run(() => _exporter.SaveCopy(sessionToSave.ProjectPath!, newPath,
                sessionToSave.ProjectId, DisplayName(newPath), cancellationToken), cancellationToken);
            var recovery = copy.RecoveryPath;
            if (!copy.Success)
            {
                return IProjectResult.Fail(recovery is null
                    ? $"Could not save project: {copy.Failure ?? "the file could not be copied."} The original project remains active."
                    : $"Could not save project. The original project remains active. The previous destination is at '{recovery}'.");
            }

            var options = BuildOptions(newPath);
            var session = new ProjectSession(sessionToSave.ProjectId, newPath, DisplayName(newPath), options);

            await _recentStore.AddAsync(session.ProjectId, session.Name, newPath);
            var retainedNote = recovery is null ? string.Empty : $" The previous destination was retained at '{recovery}'.";
            FileStream? openedFile = HoldProjectFile(newPath);
            try
            {
                if (!TryActivate(transition, session, isSaveAs: true, activeFile: openedFile))
                {
                    _exporter.RevokeApprovals(copy, session.ProjectRoot);
                    return IProjectResult.Fail($"The copy was saved to '{newPath}', but another project change took place before it could be opened.{retainedNote}");
                }
                openedFile = null;
            }
            finally
            {
                openedFile?.Dispose();
            }

            return IProjectResult.Ok(session, $"Saved project as '{session.Name}'.{retainedNote}");
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            return IProjectResult.Fail("Save As was cancelled. The original project remains active.", ex);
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

            var copy = await Task.Run(() => _exporter.SaveCopy(sessionToSave.ProjectPath!, tempPath,
                sessionToSave.ProjectId, DisplayName(tempPath)));
            if (!copy.Success)
            {
                return IProjectResult.Fail("Could not save a temporary copy: the file could not be copied.");
            }

            var options = BuildOptions(tempPath);
            var session = new ProjectSession(sessionToSave.ProjectId, tempPath, DisplayName(tempPath), options);
            FileStream? openedFile = HoldProjectFile(tempPath);
            try
            {
                if (!TryActivate(transition, session, activeFile: openedFile))
                {
                    _exporter.RevokeApprovals(copy, session.ProjectRoot);
                    return Superseded();
                }
                openedFile = null;
            }
            finally
            {
                openedFile?.Dispose();
            }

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

    /// <summary>Releases the active project's file handle when the service is disposed.</summary>
    public void Dispose()
    {
        lock (_transitionGate)
        {
            BeginTransition();
            _activeFile?.Dispose();
            _activeFile = null;
        }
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

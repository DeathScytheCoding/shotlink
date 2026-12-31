using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Exports a project's SQLite store to a fresh <c>.shotlink</c> file. Performs the atomic copy
/// (<c>VACUUM INTO</c>) and then records the manifest and portability hints so the copy is
/// self-contained and its clips can be located after the project is moved.
///
/// All work is done on short-lived contexts; no context is shared with the caller.
/// </summary>
public sealed class ProjectExporter
{
    private readonly ILogger<ProjectExporter> _logger;
    private readonly PathResolver _pathResolver;
    private readonly IProjectFileOperations _fileOperations;
    private readonly Action<string>? _stageHook;
    private readonly object _replacementGate = new();

    // Guarded by _replacementGate; copied into each ProjectWriteResult before the gate is released.
    private string? _failure;
    private IReadOnlyList<string> _addedApprovals = Array.Empty<string>();

    internal string? RecoveryPath { get; private set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectExporter"/> class.
    /// </summary>
    public ProjectExporter(ILogger<ProjectExporter>? logger, PathResolver pathResolver)
        : this(logger, pathResolver, PhysicalProjectFileOperations.Instance)
    {
    }

    internal ProjectExporter(ILogger<ProjectExporter>? logger, PathResolver pathResolver,
        IProjectFileOperations fileOperations, Action<string>? stageHook = null)
    {
        _logger = logger ?? NullLogger<ProjectExporter>.Instance;
        _pathResolver = pathResolver;
        _fileOperations = fileOperations;
        _stageHook = stageHook;
    }

    /// <summary>
    /// Copies the source store at <paramref name="sourcePath"/> to <paramref name="newPath"/> and
    /// stamps the copy with a fresh manifest (new <paramref name="projectId"/>, name, timestamps,
    /// source-path hint, and relative root). The original file is left untouched.
    /// </summary>
    /// <param name="sourcePath">The existing project file to copy.</param>
    /// <param name="newPath">The destination <c>.shotlink</c> path.</param>
    /// <param name="projectId">The project id to stamp on the copy.</param>
    /// <param name="name">The project name to stamp on the copy.</param>
    /// <returns><c>true</c> when the copy succeeded; otherwise <c>false</c>.</returns>
    public bool CopyAndStamp(string sourcePath, string newPath, Guid projectId, string name,
        CancellationToken cancellationToken = default)
        => SaveCopy(sourcePath, newPath, projectId, name, cancellationToken).Success;

    /// <summary>
    /// Performs <see cref="CopyAndStamp"/> and returns the outcome of this call, so overlapping
    /// operations cannot report each other's recovery path.
    /// </summary>
    internal ProjectWriteResult SaveCopy(string sourcePath, string newPath, Guid projectId, string name,
        CancellationToken cancellationToken = default)
    {
        lock (_replacementGate)
        {
            ResetOutcome();
            var success = CopyAndStampCore(sourcePath, newPath, projectId, name, cancellationToken);
            return new ProjectWriteResult(success, RecoveryPath, _failure, _addedApprovals);
        }
    }

    /// <summary>Withdraws media grants made for a copy that never became the active project.</summary>
    internal void RevokeApprovals(ProjectWriteResult result, string? destinationRoot)
    {
        foreach (var path in result.AddedApprovals)
            _pathResolver.AccessPolicy.RevokeFile(path, destinationRoot);
    }

    private void ResetOutcome()
    {
        RecoveryPath = null;
        _failure = null;
        _addedApprovals = Array.Empty<string>();
    }

    /// <summary>
    /// Creates an empty project at <paramref name="path"/>. The file is built beside the destination
    /// and moved into place when complete, so a failure never leaves a half-made project behind.
    /// </summary>
    internal void CreateProject(string path, Guid projectId, string name)
    {
        var absolute = Path.GetFullPath(path);
        var tempPath = CreateTempFileInDirectory(absolute);
        try
        {
            StampManifest(tempPath, projectId, name, null, absolute);
            SettleSidecarFiles(absolute);
            File.Move(tempPath, absolute, overwrite: false);
        }
        finally
        {
            DeleteStagedFiles(tempPath);
        }
    }

    private bool CopyAndStampCore(string sourcePath, string newPath, Guid projectId, string name,
        CancellationToken cancellationToken)
    {
        var absoluteNew = Path.GetFullPath(newPath);
        string? tempPath = null;
        var destinationRoot = Path.GetDirectoryName(absoluteNew);
        var addedApprovals = new List<string>();
        var promoted = false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceRoot = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            var approvedSources = CaptureSourcePaths(sourcePath, sourceRoot);
            if (destinationRoot is not null)
            {
                // Save As carries forward only consented, currently existing media locations into
                // the new project scope. Unapproved, ambiguous, and missing references stay intact
                // in the database but do not gain filesystem access as a side effect.
                foreach (var source in approvedSources.Values.Where(item => item.Exists
                             && !item.IsAccessBlocked && !item.IsAmbiguous))
                {
                    if (_pathResolver.AccessPolicy.IsApproved(source.ResolvedPath, destinationRoot))
                        continue;
                    _pathResolver.AccessPolicy.ApproveFile(source.ResolvedPath, destinationRoot);
                    addedApprovals.Add(source.ResolvedPath);
                }
            }

            // Build the export in a sibling temp file so the previous destination stays intact
            // until the very end. If copying or stamping fails, only this temp file is lost.
            tempPath = CreateTempFileInDirectory(absoluteNew);
            _stageHook?.Invoke("snapshot");
            cancellationToken.ThrowIfCancellationRequested();
            Copy(sourcePath, tempPath, cancellationToken);
            StampManifest(tempPath, projectId, name, approvedSources, absoluteNew);
            _stageHook?.Invoke("validation");
            cancellationToken.ThrowIfCancellationRequested();
            ValidateStampedCopy(tempPath, projectId, approvedSources, absoluteNew);

            // The full export succeeded; atomically swap the freshly stamped copy onto the
            // destination. The previous destination remains valid until this replace completes.
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReplaceDestination(tempPath, absoluteNew))
                return false;

            promoted = true;
            _addedApprovals = addedApprovals;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export project from {Source} to {Target}.", sourcePath, newPath);
            _failure = (ex as ProjectDestinationException)?.Message;
            return false;
        }
        finally
        {
            if (!promoted && destinationRoot is not null)
                foreach (var path in addedApprovals)
                    _pathResolver.AccessPolicy.RevokeFile(path, destinationRoot);

            // Remove the temporary copy unless ReplaceDestination moved it onto the destination.
            if (tempPath is not null)
                DeleteStagedFiles(tempPath);
        }
    }

    /// <summary>
    /// Upgrades a legacy project from a validated sibling snapshot. The original remains untouched
    /// until migration, stamping, and staged validation succeed; a uniquely named pre-upgrade copy
    /// is retained after promotion for recovery.
    /// </summary>
    public bool UpgradeProject(string path, Guid projectId, string name)
        => Upgrade(path, projectId, name).Success;

    internal ProjectWriteResult Upgrade(string path, Guid projectId, string name)
    {
        lock (_replacementGate)
        {
            ResetOutcome();
            var success = UpgradeProjectCore(path, projectId, name);
            return new ProjectWriteResult(success, RecoveryPath, _failure, _addedApprovals);
        }
    }

    private bool UpgradeProjectCore(string path, Guid projectId, string name)
    {
        var absolutePath = Path.GetFullPath(path);
        string? tempPath = null;

        try
        {
            var root = Path.GetDirectoryName(absolutePath);
            tempPath = CreateTempFileInDirectory(absolutePath);
            Copy(absolutePath, tempPath);
            Dictionary<Guid, PathResolution> approvedSources;
            using (var staged = new ProductionContext(BuildOptions(tempPath)))
            {
                MigrateForStamping(staged);
                approvedSources = CaptureSourcePaths(staged, root);
                StampManifest(staged, projectId, name, approvedSources, absolutePath);
            }
            ValidateStampedCopy(tempPath, projectId, approvedSources, absolutePath);

            return ReplaceDestination(tempPath, absolutePath, retainBackup: true,
                backupLabel: ".pre-upgrade-");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upgrade project {Path} from its staged copy.", path);
            _failure = (ex as ProjectDestinationException)?.Message;
            return false;
        }
        finally
        {
            if (tempPath is not null)
                DeleteStagedFiles(tempPath);
        }
    }

    private void DeleteStagedFiles(string tempPath)
    {
        foreach (var path in new[] { tempPath, tempPath + "-wal", tempPath + "-shm", tempPath + "-journal" })
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not remove staged project file {Temp}.", path);
            }
        }
    }

    /// <summary>
    /// Folds a crashed session's leftover write-ahead log or rollback journal into the project it
    /// belongs to. SQLite matches these files by name only, so leaving one beside a newly promoted
    /// project would apply the previous project's pages to it.
    /// </summary>
    private static void SettleSidecarFiles(string projectPath)
    {
        if (!HasUnsettledSidecar(projectPath))
            return;

        if (File.Exists(projectPath))
        {
            try
            {
                var builder = new SqliteConnectionStringBuilder
                {
                    DataSource = projectPath,
                    Mode = SqliteOpenMode.ReadWrite,
                    Pooling = false,
                    DefaultTimeout = 5,
                };
                using var connection = new SqliteConnection(builder.ConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                // The read recovers a rollback journal; the checkpoint empties the write-ahead log.
                command.CommandText = "SELECT COUNT(*) FROM sqlite_master; PRAGMA wal_checkpoint(TRUNCATE);";
                command.ExecuteNonQuery();
            }
            catch (SqliteException ex)
            {
                throw new ProjectDestinationException(
                    "The existing file at that location is in use or has unfinished changes. Close it in other apps or choose another name.", ex);
            }
        }

        if (HasUnsettledSidecar(projectPath))
            throw new ProjectDestinationException(
                "Unfinished database files from another project are at that location. Choose another name.");
    }

    private static bool HasUnsettledSidecar(string projectPath) =>
        new[] { "-wal", "-journal" }.Select(suffix => new FileInfo(projectPath + suffix))
            .Any(file => file.Exists && file.Length > 0);

    /// <summary>
    /// Chooses a uniquely named staging file beside <paramref name="absoluteNew"/> so promotion
    /// stays on the destination volume.
    /// </summary>
    private static string CreateTempFileInDirectory(string absoluteNew)
    {
        var directory = Path.GetDirectoryName(absoluteNew);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            throw new DirectoryNotFoundException("The destination folder does not exist.");

        while (true)
        {
            var candidate = Path.Combine(directory, $".shotlink-temp-{Guid.NewGuid():N}.shotlink");
            if (!File.Exists(candidate))
                return candidate;
        }
    }

    /// <summary>
    /// Atomically replaces <paramref name="absoluteNew"/> with <paramref name="tempPath"/>. The
    /// existing destination is renamed aside rather than deleted, and restored if the final move
    /// fails, so the previous file survives any failure of the swap itself.
    /// </summary>
    private bool ReplaceDestination(string tempPath, string absoluteNew, bool retainBackup = false,
        string backupLabel = ".backup-")
    {
        SettleSidecarFiles(absoluteNew);
        var backupPath = absoluteNew + backupLabel + Guid.NewGuid().ToString("N");
        var didBackup = false;
        var promoted = false;

        try
        {
            if (_fileOperations.Exists(absoluteNew))
            {
                if (_fileOperations.SupportsAtomicReplacement)
                {
                    // The staged file and destination are on the same volume. The operating
                    // system replaces the destination and creates the backup as one operation.
                    _fileOperations.Replace(tempPath, absoluteNew, backupPath);
                    didBackup = true;
                    promoted = true;
                }
                else
                {
                    _fileOperations.Move(absoluteNew, backupPath, overwrite: false);
                    didBackup = true;
                }
            }

            // Another process may have created the destination after the backup. Preserve it.
            if (!promoted)
            {
                _fileOperations.Move(tempPath, absoluteNew, overwrite: false);
                promoted = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to replace destination {Target}; restoring previous file.", absoluteNew);
            if (ex is IOException && (ex.HResult & 0xFFFF) is 32 or 33)
            {
                _failure = "The destination project is in use. Close it in other windows or choose another name.";
            }
            // Some replacement failures can leave a backup on disk. Preserve it and
            // restore it only when the destination is absent.
            if (!didBackup && _fileOperations.Exists(backupPath))
            {
                RecoveryPath = backupPath;
                if (!_fileOperations.Exists(absoluteNew))
                    didBackup = true;
            }
            if (didBackup)
            {
                try
                {
                    // Never replace a file created by another process during promotion.
                    _fileOperations.Move(backupPath, absoluteNew, overwrite: false);
                    RecoveryPath = null;
                }
                catch (Exception moveEx)
                {
                    RecoveryPath = backupPath;
                    _logger.LogCritical(moveEx,
                        "Could not restore previous destination {Target}. The recovery copy is retained at {RecoveryPath}.",
                        absoluteNew, backupPath);
                }
            }
            return false;
        }

        if (promoted && didBackup && _fileOperations.Exists(backupPath))
        {
            if (retainBackup)
            {
                RecoveryPath = backupPath;
                return true;
            }

            try
            {
                _fileOperations.Delete(backupPath);
            }
            catch (Exception ex)
            {
                // Promotion succeeded and the previous copy remains available; cleanup failure
                // must not invalidate the successful replacement.
                RecoveryPath = backupPath;
                _logger.LogWarning(ex, "Could not remove previous destination backup {BackupPath}.", backupPath);
            }
        }

        return promoted;
    }

    private void ValidateStampedCopy(string path, Guid expectedProjectId,
        IReadOnlyDictionary<Guid, PathResolution> approvedSources, string manifestPath)
    {
        var options = BuildOptions(path);
        using var context = new ProductionContext(options);
        var manifests = context.ProjectManifests.AsNoTracking().ToList();
        if (manifests.Count != 1 || manifests[0].ProjectId != expectedProjectId
            || manifests[0].FormatVersion != ShotlinkProjectManifest.CurrentFormatVersion)
            throw new InvalidDataException("The staged project manifest failed validation.");

        var connection = context.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var integrity = connection.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            if (!string.Equals(Convert.ToString(integrity.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The staged project database failed its integrity check.");

            using var foreignKeys = connection.CreateCommand();
            foreignKeys.CommandText = "PRAGMA foreign_key_check;";
            using var violations = foreignKeys.ExecuteReader();
            if (violations.Read())
                throw new InvalidDataException("The staged project contains broken database relationships.");
        }
        finally
        {
            connection.Close();
        }

        foreach (var entry in context.FileEntries.AsNoTracking())
        {
            if (!approvedSources.TryGetValue(entry.Id, out var approved) || !approved.Exists)
                continue;

            var resolved = _pathResolver.Resolve(entry, Path.GetDirectoryName(Path.GetFullPath(manifestPath)));
            if (!resolved.Exists || !PathsEqual(resolved.ResolvedPath, approved.ResolvedPath))
                throw new InvalidDataException($"Staged media resolution changed for clip '{entry.FileName}'.");
        }
    }

    private static bool PathsEqual(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);

    /// <summary>
    /// Copies the source store at <paramref name="sourcePath"/> to <paramref name="newPath"/> via
    /// an online SQLite backup. The copy is byte-faithful; no manifest is written. Used by
    /// operations that must not otherwise alter the schema.
    /// </summary>
    public void Copy(string sourcePath, string newPath, CancellationToken cancellationToken = default)
    {
        var absoluteNew = Path.GetFullPath(newPath);

        // VACUUM INTO fails with "output file already exists" if the destination already exists.
        // Remove any stale copy first so the operation is idempotent (e.g. Save As to the same path).
        if (File.Exists(absoluteNew))
            File.Delete(absoluteNew);

        // Use a raw SqliteConnection for the online backup. EF Core's connection reports a
        // spurious "output file already exists" for VACUUM INTO even when the destination is
        // absent (an EF Core connection-handling quirk), whereas the native driver succeeds.
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Pooling = false,
        };
        using var source = new SqliteConnection(builder.ConnectionString);
        source.Open();
        using var command = source.CreateCommand();
        command.CommandText = $"VACUUM INTO '{Escape(absoluteNew)}'";
        // SqliteCommand.Cancel does nothing, so interrupt the native statement to stop a long copy.
        using (cancellationToken.Register(() => SQLitePCL.raw.sqlite3_interrupt(source.Handle)))
        {
            try
            {
                command.ExecuteNonQuery();
            }
            catch (SqliteException) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }
        source.Close();
    }

    /// <summary>
    /// Validates that a store's manifest format version is understood. Throws only when a manifest
    /// declares a format version greater than <see cref="ShotlinkProjectManifest.CurrentFormatVersion"/>
    /// (future files cannot be opened). A store without a manifest (or whose manifest table has not
    /// been created yet by a pending migration) is treated as a legacy store and is allowed to open;
    /// its manifest is stamped on upgrade or the next save/save-as. This does not apply migrations.
    /// </summary>
    public void ValidateFormatVersion(string path)
    {
        var options = BuildOptions(path);
        using var ctx = new ProductionContext(options);
        ReadValidatedManifest(ctx);
    }

    internal static ShotlinkProjectManifest? ReadValidatedManifest(ProductionContext context)
    {
        var manifest = ReadManifest(context);
        if (manifest is not null && manifest.FormatVersion > ShotlinkProjectManifest.CurrentFormatVersion)
            throw new InvalidDataException(
                $"This project was saved with format version {manifest.FormatVersion}, but this app supports up to version {ShotlinkProjectManifest.CurrentFormatVersion}.");

        return manifest;
    }

    private static ShotlinkProjectManifest? ReadManifest(ProductionContext context)
    {
        if (!ManifestTableExists(context))
            return null;

        var manifests = context.ProjectManifests.AsNoTracking().Take(2).ToList();
        if (manifests.Count > 1)
            throw new InvalidDataException("The project contains more than one manifest record.");

        var manifest = manifests.SingleOrDefault();
        if (manifest is not null && (manifest.ProjectId == Guid.Empty
            || manifest.FormatVersion < 0
            || string.IsNullOrWhiteSpace(manifest.Name)))
            throw new InvalidDataException("The project manifest is missing required identity or version fields.");

        return manifest;
    }

    /// <summary>
    /// Reports whether the manifest table exists in the store opened by <paramref name="ctx"/>
    /// without applying any migrations. A legacy store that still has pending migrations has not
    /// yet created this table, so its absence signals a store that has not been upgraded.
    /// </summary>
    private static bool ManifestTableExists(ProductionContext ctx)
    {
        var connection = ctx.Database.GetDbConnection();
        var wasOpen = connection.State == System.Data.ConnectionState.Open;
        if (!wasOpen)
            connection.Open();

        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT name FROM sqlite_master WHERE type = 'table' AND name = 'ProjectManifests';";
            return command.ExecuteScalar() is not null;
        }
        finally
        {
            if (!wasOpen)
                connection.Close();
        }
    }

    /// <summary>
    /// Detects whether a store's manifest declares a format version older than the one this app
    /// writes (<see cref="ShotlinkProjectManifest.CurrentFormatVersion"/>). This is the D14 signal:
    /// an older project that a future upgrade would make unavailable to older ShotLink versions. A
    /// store without a manifest (never stamped) is treated as a legacy store. Returns <c>false</c>
    /// for stores this app has already written.
    /// </summary>
    /// <remarks>
    /// This intentionally does NOT apply pending migrations: detecting a legacy store must not
    /// alter the on-disk schema. Migration happens only when the user accepts the upgrade in
    /// <see cref="ProjectService.UpgradeAsync"/>. A store whose manifest table does not yet exist
    /// (a legacy store with pending migrations that has never been upgraded) is treated as legacy.
    /// </remarks>
    public bool DetectLegacyProject(string path)
    {
        var options = BuildOptions(path);
        using var ctx = new ProductionContext(options);

        var manifest = ReadManifest(ctx);
        return manifest is null || manifest.FormatVersion < ShotlinkProjectManifest.CurrentFormatVersion;
    }

    /// <summary>
    /// Writes a manifest onto the store at <paramref name="path"/> (id, name, timestamps,
    /// source-path hint, relative root). Intended for the freshly created project file in
    /// <see cref="ProjectService.CreateAsync"/>, where stamping directly on the source avoids the
    /// source/destination self-overlap that a same-path <see cref="CopyAndStamp"/> would cause.
    /// </summary>
    /// <param name="path">The <c>.shotlink</c> file to stamp.</param>
    /// <param name="projectId">The project id to stamp on the manifest.</param>
    /// <param name="name">The project name to stamp on the manifest.</param>
    public void StampManifest(string path, Guid projectId, string name)
        => StampManifest(path, projectId, name, null);

    private Dictionary<Guid, PathResolution> CaptureSourcePaths(string sourcePath, string? sourceRoot)
    {
        using var context = new ProductionContext(BuildOptions(sourcePath));
        return CaptureSourcePaths(context, sourceRoot);
    }

    private Dictionary<Guid, PathResolution> CaptureSourcePaths(ProductionContext context, string? sourceRoot)
    {
        var captured = new Dictionary<Guid, PathResolution>();
        foreach (var entry in context.FileEntries.AsNoTracking().ToList())
            captured[entry.Id] = _pathResolver.Resolve(entry, sourceRoot);
        return captured;
    }

    private void StampManifest(string path, Guid projectId, string name,
        IReadOnlyDictionary<Guid, PathResolution>? approvedSources, string? manifestPath = null)
    {
        using var context = new ProductionContext(BuildOptions(path));
        MigrateForStamping(context);
        StampManifest(context, projectId, name, approvedSources, manifestPath ?? path);
    }

    private void MigrateForStamping(ProductionContext context)
    {
        _stageHook?.Invoke("migration");
        context.Database.Migrate();
    }

    private void StampManifest(ProductionContext ctx, Guid projectId, string name,
        IReadOnlyDictionary<Guid, PathResolution>? approvedSources, string manifestPath)
    {
        var absolute = Path.GetFullPath(manifestPath);
        var root = Path.GetDirectoryName(absolute)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var now = DateTime.UtcNow;

        var manifests = ctx.ProjectManifests.ToList();
        var manifest = manifests.FirstOrDefault(item => item.ProjectId == projectId);
        if (manifest is null)
        {
            manifest = new ShotlinkProjectManifest
            {
                ProjectId = projectId,
                CreatedUtc = now,
                MediaFolderHint = manifests.LastOrDefault()?.MediaFolderHint,
            };
            ctx.ProjectManifests.Add(manifest);
        }

        ctx.ProjectManifests.RemoveRange(manifests.Where(item => item.ProjectId != projectId));
        manifest.Name = name;
        manifest.FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion;
        manifest.UpdatedUtc = now;
        manifest.SourcePathHint = absolute;
        manifest.RelativeRootHint = root;

        // For Save As, use paths resolved in the source session before changing roots. Resolving
        // the old relative hint against the destination can silently select same-named footage.
        if (root is not null)
        {
            foreach (var entry in ctx.FileEntries.ToList())
            {
                if (approvedSources is not null && approvedSources.TryGetValue(entry.Id, out var source))
                {
                    if (source.Exists)
                    {
                        entry.FilePath = source.ResolvedPath;
                        entry.RelativePathHint = IsWithinRoot(source.ResolvedPath, root)
                            ? _pathResolver.ComputeRelativePath(source.ResolvedPath, root)
                            : null;
                    }
                    else
                    {
                        // Missing, blocked, and ambiguous sources retain their stored references.
                        // Save As must not rewrite paths based on a candidate the user did not
                        // approve or a missing path that may later be relinked.
                    }
                    continue;
                }

                var resolved = _pathResolver.Resolve(entry, root);
                if (resolved.Exists)
                {
                    entry.FilePath = resolved.ResolvedPath;
                    entry.RelativePathHint = _pathResolver.ComputeRelativePath(resolved.ResolvedPath, root);
                }
                // Keep unresolved references intact. A missing or unapproved file may be relinked
                // later, and Save As must not silently erase its portability hint.
            }
        }
 
        ctx.SaveChanges();
    }

    private static bool IsWithinRoot(string path, string root)
    {
        var fullPath = Path.GetFullPath(path);
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(fullRoot, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);
    }

    private static DbContextOptions<ProductionContext> BuildOptions(string path)
    {
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        // Disable pooling so the SQLite connection releases its file handle on context disposal.
        // Without this, a pooled connection keeps the .shotlink file open, and the next Save As
        // (which deletes the destination before copying) fails with an access-denied delete.
        var csb = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
        builder.UseSqlite(csb.ConnectionString);
        return builder.Options;
    }

    private static string Escape(string path) => path.Replace("'", "''");
}

/// <summary>The outcome of one Save As or upgrade.</summary>
/// <param name="Success">Whether the new file is in place.</param>
/// <param name="RecoveryPath">Where the previous file was kept, when it was.</param>
/// <param name="Failure">A user-facing reason, when one is known.</param>
/// <param name="AddedApprovals">Media files newly approved for the destination folder.</param>
internal sealed record ProjectWriteResult(bool Success, string? RecoveryPath, string? Failure,
    IReadOnlyList<string> AddedApprovals);

/// <summary>The destination cannot be replaced safely. The message is suitable for the user.</summary>
internal sealed class ProjectDestinationException(string message, Exception? inner = null)
    : IOException(message, inner);

internal interface IProjectFileOperations
{
    bool SupportsAtomicReplacement => false;
    bool Exists(string path);
    void Move(string sourcePath, string destinationPath, bool overwrite);
    void Replace(string sourcePath, string destinationPath, string backupPath) =>
        throw new NotSupportedException();
    void Delete(string path);
}

internal sealed class PhysicalProjectFileOperations : IProjectFileOperations
{
    public static PhysicalProjectFileOperations Instance { get; } = new();

    private PhysicalProjectFileOperations() { }

    public bool SupportsAtomicReplacement => true;
    public bool Exists(string path) => File.Exists(path);
    public void Move(string sourcePath, string destinationPath, bool overwrite) =>
        File.Move(sourcePath, destinationPath, overwrite);
    public void Replace(string sourcePath, string destinationPath, string backupPath) =>
        File.Replace(sourcePath, destinationPath, backupPath);
    public void Delete(string path) => File.Delete(path);
}

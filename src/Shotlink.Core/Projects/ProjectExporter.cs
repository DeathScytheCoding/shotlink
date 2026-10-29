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

    /// <summary>
    /// Initializes a new instance of the <see cref="ProjectExporter"/> class.
    /// </summary>
    public ProjectExporter(ILogger<ProjectExporter>? logger, PathResolver pathResolver)
    {
        _logger = logger ?? NullLogger<ProjectExporter>.Instance;
        _pathResolver = pathResolver;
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
    public bool CopyAndStamp(string sourcePath, string newPath, Guid projectId, string name)
    {
        var absoluteNew = Path.GetFullPath(newPath);

        // Build the export in a sibling temp file so the previous destination stays intact until
        // the very end. If the copy or manifest stamping fails, only the temp file is lost; an
        // existing destination is never left deleted or partially replaced.
        var tempPath = CreateTempFileInDirectory(absoluteNew);

        try
        {
            Copy(sourcePath, tempPath);
            StampManifest(tempPath, projectId, name);

            // The full export succeeded; atomically swap the freshly stamped copy onto the
            // destination. The previous destination remains valid until this replace completes.
            if (!ReplaceDestination(tempPath, absoluteNew))
                return false;

            FixupSourcePathHint(absoluteNew);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export project from {Source} to {Target}.", sourcePath, newPath);
            return false;
        }
        finally
        {
            // Remove the temporary copy unless ReplaceDestination moved it onto the destination.
            try
            {
                if (!string.Equals(tempPath, absoluteNew, StringComparison.OrdinalIgnoreCase) && File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not remove temporary export file {Temp}.", tempPath);
            }
        }
    }

    /// <summary>
    /// Creates a uniquely named temporary export file beside <paramref name="absoluteNew"/> when
    /// that directory is writable, falling back to the system temp folder. Creating the temp file
    /// in the destination's directory keeps the final replace on the same volume.
    /// </summary>
    private static string CreateTempFileInDirectory(string absoluteNew)
    {
        var directory = Path.GetDirectoryName(absoluteNew);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            directory = Path.GetTempPath();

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
    private bool ReplaceDestination(string tempPath, string absoluteNew)
    {
        var backupPath = absoluteNew + ".old";
        var didBackup = false;

        try
        {
            if (File.Exists(absoluteNew))
            {
                File.Move(absoluteNew, backupPath, overwrite: false);
                didBackup = true;
            }

            File.Move(tempPath, absoluteNew, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to replace destination {Target}; restoring previous file.", absoluteNew);
            if (didBackup)
            {
                try { File.Move(backupPath, absoluteNew, overwrite: true); }
                catch (Exception moveEx)
                {
                    _logger.LogError(moveEx, "Could not restore previous destination {Target}.", absoluteNew);
                }
            }
            return false;
        }
        finally
        {
            if (didBackup && File.Exists(backupPath))
            {
                try { File.Delete(backupPath); }
                catch { /* best-effort backup cleanup */ }
            }
        }
    }

    /// <summary>
    /// Re-points the stamped manifest's source-path hint from the temporary export file onto the
    /// destination. <see cref="StampManifest(string, Guid, string)"/> stamps the hint against the
    /// file it writes; because that file is now the destination after the swap, the hint must be
    /// updated so it records the project's real path rather than the deleted temporary file.
    /// </summary>
    private void FixupSourcePathHint(string absoluteNew)
    {
        try
        {
            var options = BuildOptions(absoluteNew);
            using var ctx = new ProductionContext(options);
            var manifest = ctx.ProjectManifests.FirstOrDefault();
            System.Console.WriteLine($"DEBUG Fixup manifest={(manifest is null ? "null" : manifest.SourcePathHint)} exists={File.Exists(manifest?.SourcePathHint)} absoluteNew={absoluteNew}");
            if (manifest is null)
                return;

            manifest.SourcePathHint = absoluteNew;
            ctx.SaveChanges();
        }
        catch (Exception ex)
        {
            System.Console.Error.WriteLine("DEBUG Fixup threw: " + ex.ToString());
            _logger.LogWarning(ex, "Could not update manifest source-path hint for {Path}.", absoluteNew);
        }
    }

    /// <summary>
    /// Copies the source store at <paramref name="sourcePath"/> to <paramref name="newPath"/> via
    /// an online SQLite backup. The copy is byte-faithful; no manifest is written. Used by
    /// operations that must not otherwise alter the schema.
    /// </summary>
    public void Copy(string sourcePath, string newPath)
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
        command.ExecuteNonQuery();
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

        // A legacy store may still have pending migrations, so its manifest table might not exist
        // yet. Query the catalog directly so we can distinguish "no manifest" (legacy) from "a
        // manifest declaring a future version" (rejected) without catching the exception we throw.
        if (!ManifestTableExists(ctx))
            return;

        var manifest = ctx.ProjectManifests.AsNoTracking().FirstOrDefault();
        if (manifest is null)
            return;

        if (manifest.FormatVersion > ShotlinkProjectManifest.CurrentFormatVersion)
            throw new InvalidDataException(
                $"This project was saved with format version {manifest.FormatVersion}, but this app supports up to version {ShotlinkProjectManifest.CurrentFormatVersion}.");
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

        // The manifest table may not exist yet for a store that still has pending migrations; that
        // is exactly the legacy case, so a missing table is treated as legacy.
        if (!ManifestTableExists(ctx))
            return true;

        var manifest = ctx.ProjectManifests.AsNoTracking().FirstOrDefault();
        if (manifest is null)
            return true;

        return manifest.FormatVersion < ShotlinkProjectManifest.CurrentFormatVersion;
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
    {
        var options = BuildOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var absolute = Path.GetFullPath(path);
        var root = Path.GetDirectoryName(absolute)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var now = DateTime.UtcNow;

        // Preserve an externally-scanned media folder across the copy so a relinked project stays
        // portable. When absent, the copy inherits the source manifest's media folder (if any).
        string? mediaFolder = null;
        foreach (var existing in ctx.ProjectManifests.ToList())
            mediaFolder = existing.MediaFolderHint;

        var manifest = new ShotlinkProjectManifest
        {
            ProjectId = projectId,
            Name = name,
            FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion,
            CreatedUtc = now,
            UpdatedUtc = now,
            SourcePathHint = absolute,
            RelativeRootHint = root,
            MediaFolderHint = mediaFolder,
        };
        // Replace any existing manifest so the store holds a single row. A repeated Save As must
        // not accumulate additional manifest rows.
        ctx.ProjectManifests.RemoveRange(ctx.ProjectManifests.ToList());
        ctx.ProjectManifests.Add(manifest);

        // Re-point every FileEntry's relative hint to the new project root. The hint is derived
        // from the media's actual current location relative to the new root, so a project moved
        // (with its media folder) to a different directory keeps its clips resolvable. When a
        // file's stored absolute path escapes the new root, search the new root for the file by
        // name so the hint reflects the new location instead of being dropped as missing.
        if (root is not null)
        {
            foreach (var entry in ctx.FileEntries.ToList())
            {
                var resolved = _pathResolver.Resolve(entry, root);
                if (resolved.Exists)
                {
                    entry.FilePath = resolved.ResolvedPath;
                    entry.RelativePathHint = _pathResolver.ComputeRelativePath(resolved.ResolvedPath, root);
                    continue;
                }

                // The stored absolute path no longer exists inside the new root. This happens when
                // the project (and its media) moved: re-point the entry to a file with the same
                // name found within the new root. Search by the filename from the stored absolute
                // path (which is always populated), falling back to the stored file name if empty.
                var searchName = Path.GetFileName(entry.FilePath);
                if (string.IsNullOrWhiteSpace(searchName))
                    searchName = entry.FileName;
 
                var moved = FindInRoot(root, searchName);
                if (moved is null)
                {
                    // Media is genuinely missing after the move; keep the entry but clear its hint
                    // so the UI reports it as missing rather than silently resolving to a wrong path.
                    entry.RelativePathHint = null;
                }
                else
                {
                    entry.FilePath = moved;
                    entry.RelativePathHint = _pathResolver.ComputeRelativePath(moved, root);
                }
            }
        }
 
        ctx.SaveChanges();
    }

    /// <summary>
    /// Finds a file with the given name inside <paramref name="root"/> without following reparse
    /// points. Returns the absolute path, or null if no such file exists.
    /// </summary>
    private static string? FindInRoot(string root, string fileName)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(fileName))
            return null;

        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            string[] subDirs;
            string[] files;
            try
            {
                subDirs = Directory.EnumerateDirectories(current).ToArray();
                files = Directory.EnumerateFiles(current).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                if (!string.Equals(Path.GetFileName(file), fileName, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch { /* include even if attributes cannot be read */ }
                return file;
            }

            foreach (var dir in subDirs)
            {
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0)
                        stack.Push(dir);
                }
                catch { /* skip directories whose attributes cannot be read */ }
            }
        }

        return null;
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

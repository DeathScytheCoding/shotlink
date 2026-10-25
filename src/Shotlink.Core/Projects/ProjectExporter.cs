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
        try
        {
            var absoluteNew = Path.GetFullPath(newPath);

            // Remove a stale target so the copy never races with an existing file.
            if (File.Exists(absoluteNew))
            {
                try { File.Delete(absoluteNew); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not remove existing file at {Path} before copy.", absoluteNew);
                    return false;
                }
            }

            Copy(sourcePath, absoluteNew);

            StampManifest(absoluteNew, projectId, name);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to export project from {Source} to {Target}.", sourcePath, newPath);
            return false;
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
    /// (future files cannot be opened). A store without a manifest is treated as a legacy store and
    /// is allowed to open; its manifest is stamped on the next save/save-as.
    /// </summary>
    public void ValidateFormatVersion(string path)
    {
        var options = BuildOptions(path);
        using var ctx = new ProductionContext(options);

        var manifest = ctx.ProjectManifests.AsNoTracking().FirstOrDefault();
        if (manifest is null)
            return;

        if (manifest.FormatVersion > ShotlinkProjectManifest.CurrentFormatVersion)
            throw new InvalidDataException(
                $"This project was saved with format version {manifest.FormatVersion}, but this app supports up to version {ShotlinkProjectManifest.CurrentFormatVersion}.");
    }

    /// <summary>
    /// Detects whether a store's manifest declares a format version older than the one this app
    /// writes (<see cref="ShotlinkProjectManifest.CurrentFormatVersion"/>). This is the D14 signal:
    /// an older project that a future upgrade would make unavailable to older ShotLink versions. A
    /// store without a manifest (never stamped) is treated as a legacy store. Returns <c>false</c>
    /// for stores this app has already written.
    /// </summary>
    public bool DetectLegacyProject(string path)
    {
        var options = BuildOptions(path);
        using var ctx = new ProductionContext(options);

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

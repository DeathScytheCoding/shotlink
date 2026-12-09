using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Copies every shot's linked clips into a per-shot folder tree beneath a titled destination.
/// Given a destination folder and a title, it creates <c><title>/</c>, a subfolder for each
/// shot (named after the shot, falling back to the shot id), and copies each linked clip's resolved
/// source file into its shot's subfolder. Clips whose media is missing are skipped and counted; a
/// per-file copy failure is recorded but does not abort the export. All work is done on a
/// short-lived context; no context is shared with the caller.
/// </summary>
public sealed class ClipFolderExporter
{
    private readonly ILogger<ClipFolderExporter> _logger;
    private readonly PathResolver _pathResolver;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClipFolderExporter"/> class.
    /// </summary>
    /// <param name="logger">Diagnostic logger for copy failures.</param>
    /// <param name="pathResolver">
    /// Stateless resolver that maps a <see cref="FileEntry"/> path to an absolute location. Shared
    /// via DI; do not construct a second path-resolution implementation.
    /// </param>
    public ClipFolderExporter(ILogger<ClipFolderExporter>? logger, PathResolver pathResolver)
    {
        _logger = logger ?? NullLogger<ClipFolderExporter>.Instance;
        _pathResolver = pathResolver;
    }

    /// <summary>
    /// Copies each shot's linked clips into a per-shot folder tree beneath <c><destinationFolder>/<title>/</c>
    /// and returns a summary. All shots in the active project are exported, not just a selected one.
    /// A destination folder matching <paramref name="title"/> is never overwritten; a numeric suffix
    /// is appended instead. Per-file copy failures and missing media are recorded in the result.
    /// </summary>
    /// <param name="options">
    /// The active store's context options. A short-lived <see cref="ProductionContext"/> is created
    /// from them to read shots and their clip links.
    /// </param>
    /// <param name="destinationFolder">
    /// The folder under which the titled export tree is created.
    /// </param>
    /// <param name="title">
    /// The title folder name. Used exactly as typed; when a folder of that name already exists a
    /// numeric suffix is appended to find a free name.
    /// </param>
    /// <param name="cancellationToken">Token used to cancel the export.</param>
    /// <returns>A <see cref="ClipExportResult"/> summarizing the export.</returns>
    public async Task<ClipExportResult> ExportAsync(
        DbContextOptions<ProductionContext> options,
        string destinationFolder,
        string title,
        CancellationToken cancellationToken = default,
        IProgress<int>? progress = null)
    {
        // Normalize the destination root so trailing separators do not create empty path segments.
        var destinationRoot = Path.GetFullPath(destinationFolder.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        // Resolve a free title folder before copying so an existing folder is never overwritten.
        var titleFolder = ResolveAvailableTitleFolder(destinationRoot, title);
        Directory.CreateDirectory(titleFolder);

        var errors = new List<string>();
        var copied = 0;
        var missing = 0;

        // Two distinct clips can resolve to the same destination: a shot linking two files with the
        // same basename, or two shots whose names sanitize to the same subfolder. Without collision
        // handling the second File.Copy overwrites the first (overwrite: true) and silently discards
        // it while still counting both as copied. Track collisions so the summary can report them and
        // ResolveCollisionSafeDestination writes each to a distinct path instead of overwriting.
        var collisions = 0;

        // The project root locates relative media hints. When it cannot be determined (an unsaved
        // session), null lets the resolver fall back to each entry's stored absolute path.
        var projectRoot = ProjectRootOf(options);

        await using var context = new ProductionContext(options);

        // Order shots by the user's stored shot order, with CreatedAt then Id as deterministic
        // tiebreakers. When two shots sanitize to the same subfolder (or a shot links two clips
        // sharing a basename), the collision handler assigns the base filename to whichever clip is
        // copied first. Without a stable order the query returns rows in an unspecified sequence, so
        // exports would not be reproducible run to run.
        var shots = await context.Shots.AsNoTracking()
            .OrderBy(s => s.Order)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        // Total work items is the number of clip links across all shots. Missing links still count
        // as work so the progress bar advances even when a clip's media is absent.
        var totalClips = await context.ShotClips.CountAsync(cancellationToken);

        // Track processed links so the progress dialog can advance toward completion.
        var processed = 0;

        // Report an initial 0% so the progress control is visible immediately.
        ReportProgress(progress, 0, totalClips);

        foreach (var shot in shots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var links = await context.ShotClips
                .Where(sc => sc.ShotId == shot.Id)
                .OrderBy(sc => sc.Order)
                .Include(sc => sc.FileEntry)
                .ToListAsync(cancellationToken);

            var shotFolder = Path.Combine(titleFolder, SubfolderName(shot));
            Directory.CreateDirectory(shotFolder);

            foreach (var link in links)
            {
                var fileEntry = link.FileEntry;
                if (fileEntry is null)
                {
                    missing++;
                    processed++;
                    ReportProgress(progress, processed, totalClips);
                    continue;
                }

                var resolution = _pathResolver.Resolve(fileEntry, projectRoot);
                if (!resolution.Exists)
                {
                    missing++;
                    processed++;
                    ReportProgress(progress, processed, totalClips);
                    continue;
                }

                try
                {
                    // The destination name is the clip's stored name (FileEntry.FileName), not the
                    // physical source file's basename. Two distinct clips can share a clip name while
                    // living at different paths; deriving from the source path would name them
                    // differently and never surface the collision. Deriving from the clip name makes
                    // the collision handler fire, so both clips survive under distinct paths.
                    var fileName = fileEntry.FileName;
                    var plainDestination = Path.Combine(shotFolder, fileName);

                    // Two clips can target the same destination: two clips with the same clip name,
                    // or two shots whose names sanitized to the same subfolder. ResolveCollisionSafeDestination
                    // never returns an existing path, so overwrite: true here cannot clobber a differently
                    // sourced clip — distinct FileEntry identities stay distinct on disk.
                    var destination = ResolveCollisionSafeDestination(shotFolder, fileName);
                    if (!destination.Equals(plainDestination, StringComparison.OrdinalIgnoreCase))
                        collisions++;

                    File.Copy(resolution.ResolvedPath, destination, overwrite: true);
                    copied++;
                }
                catch (Exception ex)
                {
                    errors.Add(FormatError(shot, ex));
                    _logger.LogError(ex, "Failed to copy clip for shot {ShotId}.", shot.Id);
                }

                processed++;
                ReportProgress(progress, processed, totalClips);
            }
        }

        // Ensure the progress bar shows completion even when there were no clips to process.
        ReportProgress(progress, totalClips, totalClips);

        return new ClipExportResult
        {
            DestinationFolder = titleFolder,
            CopiedCount = copied,
            MissingCount = missing,
            CollisionsCount = collisions,
            ErrorsCount = errors.Count,
            Errors = errors,
        };
    }

    /// <summary>
    /// Computes the directory containing the active store's <c>.shotlink</c> file by reading the
    /// connection string from a short-lived context, mirroring
    /// <see cref="ProjectExporter.ManifestTableExists"/>. Returns null when the DataSource cannot be
    /// determined so <see cref="PathResolver"/> falls back to each entry's stored absolute path.
    /// </summary>
    private string? ProjectRootOf(DbContextOptions<ProductionContext> options)
    {
        string? dataSource = null;
        try
        {
            using var ctx = new ProductionContext(options);
            var connection = ctx.Database.GetDbConnection();
            var wasOpen = connection.State == System.Data.ConnectionState.Open;
            if (!wasOpen)
                connection.Open();

            try
            {
                dataSource = ExtractDataSource(connection.ConnectionString);
            }
            finally
            {
                if (!wasOpen)
                    connection.Close();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not determine project root from the active store; falling back to absolute file paths.");
        }

        if (string.IsNullOrEmpty(dataSource))
            return null;

        // Belt-and-suspenders: even if extraction ever leaves a stray separator, keep the root clean.
        dataSource = dataSource.TrimStart('=', ':', ';');
        return Path.GetDirectoryName(dataSource)
            ?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// Extracts the <c>Data Source</c> value from a SQLite connection string. Handles both quoted
    /// and unquoted values and stops at the next clause separator.
    /// </summary>
    private static string? ExtractDataSource(string connectionString)
    {
        if (string.IsNullOrEmpty(connectionString))
            return null;

        const string key = "data source";
        var index = connectionString.IndexOf(key, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;

        var start = index + key.Length;
        while (start < connectionString.Length &&
               (char.IsWhiteSpace(connectionString[start]) ||
                connectionString[start] == '=' ||
                connectionString[start] == ':' ||
                connectionString[start] == ';'))
            start++;

        if (start >= connectionString.Length)
            return null;

        if (connectionString[start] == '"')
        {
            var end = connectionString.IndexOf('"', start + 1);
            return end < 0
                ? connectionString.Substring(start + 1)
                : connectionString.Substring(start + 1, end - start - 1);
        }

        var endToken = connectionString.IndexOf(';', start);
        return endToken < 0
            ? connectionString.Substring(start).Trim()
            : connectionString.Substring(start, endToken - start).Trim();
    }

    /// <summary>
    /// Computes the subfolder name for a shot: the trimmed <see cref="Shot.Name"/>, or the shot id
    /// when the name is empty. The name is sanitized with the same rule
    /// <c>Shotlink.Desktop.Views.Dialogs.NewProjectDialog.Sanitize</c> uses.
    /// </summary>
    private static string SubfolderName(Shot shot)
    {
        var name = (shot.Name ?? string.Empty).Trim();
        return string.IsNullOrEmpty(name) ? shot.Id.ToString() : Sanitize(name);
    }

    /// <summary>
    /// Finds a free folder named after <paramref name="title"/> under <paramref name="destinationRoot"/>.
    /// When the folder exists, <c> - 1</c>, <c> - 2</c>, ... are appended until a free name is found.
    /// </summary>
    private static string ResolveAvailableTitleFolder(string destinationRoot, string title)
    {
        var candidate = Path.Combine(destinationRoot, title);
        if (!Directory.Exists(candidate))
            return candidate;

        var index = 1;
        while (true)
        {
            var next = Path.Combine(destinationRoot, $"{title} - {index}");
            if (!Directory.Exists(next))
                return next;
            index++;
        }
    }

    /// <summary>
    /// Resolves a copy destination inside <paramref name="folder"/> for <paramref name="fileName"/>
    /// that does not clobber a file already copied in this run. The plain
    /// <c><paramref name="folder"/>/<paramref name="fileName"/></c> is returned when it is free; when
    /// a file of that name already exists a <c> - 1</c>, <c> - 2</c>, ... suffix is appended to the
    /// base name (preserving the extension) until a free name is found.
    ///
    /// This is what keeps two distinct clips from discarding each other: a shot that links two files
    /// with the same basename, or two shots whose names sanitized to the same subfolder, each write
    /// to a distinct path instead of the second <c>File.Copy</c> overwriting the first. The returned
    /// path never matches an existing file, so the caller's <c>overwrite: true</c> cannot clobber a
    /// differently sourced clip.
    /// </summary>
    private static string ResolveCollisionSafeDestination(string folder, string fileName)
    {
        var candidate = Path.Combine(folder, fileName);
        if (!File.Exists(candidate))
            return candidate;

        // Append the numeric suffix before the extension so a collision of "clip.mp4" becomes
        // "clip.mp4 - 1", "clip.mp4 - 2", ... The collision sibling stays visually tied to the
        // original file while keeping the same extension.
        var extension = Path.GetExtension(fileName);
        var index = 1;
        while (true)
        {
            var collisionName = $"{fileName} - {index}{extension}";
            var next = Path.Combine(folder, collisionName);
            if (!File.Exists(next))
                return next;
            index++;
        }
    }

    /// <summary>
    /// Builds a per-shot error message. Falls back to the shot id when the name is empty so the
    /// caller can always identify which shot failed to copy.
    /// </summary>
    private static string FormatError(Shot shot, Exception ex)
    {
        var label = string.IsNullOrWhiteSpace(shot.Name) ? shot.Id.ToString() : shot.Name;
        return $"Failed to copy clip for shot {label}: {ex.Message}";
    }

    /// <summary>
    /// Replaces invalid filename characters with <c>_</c> and trims trailing dots and spaces, the
    /// same rule <c>Shotlink.Desktop.Views.Dialogs.NewProjectDialog.Sanitize</c> applies to project
    /// names so the subfolder name is always valid on the host filesystem.
    /// </summary>
    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
            return name.Trim('.', ' ');
        }
    
        /// <summary>
        /// Reports progress as a percentage (0-100) of processed clip links. No-op when no progress
        /// sink is supplied or when the total work is unknown.
        /// </summary>
        private static void ReportProgress(IProgress<int>? progress, int processed, int total)
        {
            if (progress is null || total <= 0)
                return;
    
            var percent = Math.Clamp((processed * 100) / total, 0, 100);
            progress.Report(percent);
        }
    }

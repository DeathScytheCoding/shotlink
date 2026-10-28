using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
 
 namespace Shotlink.Core.Services;

/// <summary>
/// Service for discovering video files in a folder tree, extracting filesystem and media metadata,
/// and persisting <see cref="FileEntry"/> records to the database.
/// </summary>
/// <remarks>
/// This service is UI-independent: it does not reference any Avalonia types and never touches the
/// UI dispatcher. FFprobe is executed asynchronously without opening a console window.
/// </remarks>
public sealed class FileScannerService : IFileScannerService
{
    /// <summary>
    /// Extension points that are recognized as video files. Case-insensitive matching is applied
    /// against file names. This collection is intended to be trivially extensible.
    /// </summary>
    public static HashSet<string> SupportedVideoExtensions { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4",
        ".mov",
        ".mxf",
        ".avi",
        ".mkv",
        ".webm",
        ".m4v",
    };

    // ffprobe's default JSON output key names.
    private const string DurationKey = "duration";
    private const string CodecKey = "codec_name";

    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly ILogger<FileScannerService> _logger;
    private readonly PathResolver _pathResolver;
 
     /// <summary>
     /// Initializes a new instance of the <see cref="FileScannerService"/> class.
     /// </summary>
     /// <param name="dbOptions">The DbContext options used to persist <see cref="FileEntry"/> records.</param>
     /// <param name="logger">Logger used to report per-file issues such as FFprobe failures.</param>
     /// <param name="pathResolver">Resolver that stamps the portable relative hint on each entry.</param>
     public FileScannerService(
         DbContextOptions<ProductionContext> dbOptions,
         ILogger<FileScannerService> logger,
         PathResolver pathResolver)
     {
         _dbOptions = dbOptions;
         _logger = logger;
         _pathResolver = pathResolver;
     }

    /// <summary>
    /// Scans a folder for video files, extracts metadata, and persists <see cref="FileEntry"/> records.
    /// </summary>
    /// <param name="folderPath">The path to the folder to scan.</param>
    /// <param name="cancellationToken">Token used to cancel the scan.</param>
    /// <returns>The list of <see cref="FileEntry"/> records discovered or updated.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="folderPath"/> is null or blank.</exception>
    /// <exception cref="DirectoryNotFoundException">Thrown when <paramref name="folderPath"/> does not exist or is not a directory.</exception>
    public async Task<FileScanResult> ScanFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default,
        string? projectRoot = null,
        DbContextOptions<ProductionContext>? databaseOptions = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            throw new ArgumentException("Folder path must be provided.", nameof(folderPath));
        }

        var absolutePath = Path.GetFullPath(folderPath);

        // Directory.Exists returns true only for directories, so this also validates
        // that the path is not a file.
        if (!Directory.Exists(absolutePath))
        {
            throw new DirectoryNotFoundException($"The folder does not exist or is not a directory: {absolutePath}.");
        }

        // Recursively enumerate files without following symlinks/reparse points
        // to prevent infinite directory traversal.
        var files = EnumerateVideoFiles(absolutePath, cancellationToken)
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToArray();

        return await ScanFilesCoreAsync(files, cancellationToken, projectRoot, databaseOptions ?? _dbOptions);
    }

    /// <inheritdoc />
    public Task<FileScanResult> ScanFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions,
        ScanMode mode = ScanMode.Add)
    {
        var files = filePaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Where(path => SupportedVideoExtensions.Contains(Path.GetExtension(path)) && File.Exists(path))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        return mode == ScanMode.Refresh
            ? RefreshFilesAsync(files, cancellationToken, projectRoot, databaseOptions)
            : ScanFilesCoreAsync(files, cancellationToken, projectRoot, databaseOptions);
    }

    /// <inheritdoc />
    public Task<FileScanResult> RefreshFilesAsync(
        IReadOnlyCollection<string> filePaths,
        CancellationToken cancellationToken,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions)
    {
        return ScanFilesCoreAsync(
            filePaths, cancellationToken, projectRoot, databaseOptions, ScanMode.Refresh);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<FileEntry>> LoadFilesAsync(
        DbContextOptions<ProductionContext> databaseOptions,
        string? projectRoot,
        CancellationToken cancellationToken = default)
    {
        await using var context = new ProductionContext(databaseOptions);
        var entries = await context.FileEntries
            .AsNoTracking()
            .OrderBy(entry => entry.FileName)
            .ToListAsync(cancellationToken);

        foreach (var entry in entries)
            entry.IsUnavailable = entry.IsMissing(projectRoot);

        return entries;
    }

    private async Task<FileScanResult> ScanFilesCoreAsync(
        IReadOnlyCollection<string> files,
        CancellationToken cancellationToken,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions,
        ScanMode mode = ScanMode.Add)
    {
        var newEntries = new List<FileEntry>();
        var alreadyPresentIds = new List<Guid>();

        // All entries that need to be persisted this scan — both genuinely new rows (added) and
        // existing rows whose metadata was refreshed (updated in place). A scan that only touches
        // existing files produces an empty NewEntries list but must still persist metadata updates.
        var toPersist = new List<FileEntry>();

        // Hoist ffprobe resolution to once per scan rather than once per file.
        var ffprobePath = FindFfprobe();

        // Open a single context and prefetch existing FileEntries once, keyed by normalized
        // absolute path, so the per-file loop never opens a database connection. The context is
        // held for the whole scan so the final persist is a single SaveChanges call.
        // The active project's options target its .shotlink file. The constructor options remain
        // as a fallback for existing standalone scanner callers and tests; the desktop workflow
        // always passes the currently opened project's options.
        await using var context = new ProductionContext(databaseOptions);
        var paths = files.Select(NormalizePath).Distinct().ToList();
        var existingIds = new HashSet<Guid>();
        var existingByPath = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var existing in await context.FileEntries
                     .Where(fe => paths.Contains(fe.FilePath))
                     .ToListAsync(cancellationToken))
        {
            existingIds.Add(existing.Id);
            existingByPath[existing.FilePath] = existing;
        }

        foreach (var file in files)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var entry = await ProcessFileAsync(file, cancellationToken, existingByPath, ffprobePath);

            if (entry is null)
                continue;

            // Classify the entry by whether its identity was already in the project. A pre-existing
            // FileEntry keeps its Guid (updated in place), so a scan that only touches existing files
            // yields an empty NewEntries list and lets the caller report a no-op.
            if (existingIds.Contains(entry.Id))
            {
                alreadyPresentIds.Add(entry.Id);
                toPersist.Add(entry); // metadata refreshed; must still be persisted
            }
            else
            {
                // Refresh mode only updates metadata for files that already exist; a file that is
                // genuinely new is skipped so we never create rows the caller didn't ask to add.
                if (mode == ScanMode.Refresh)
                    continue;

                newEntries.Add(entry);
                toPersist.Add(entry);
            }
        }

        // In refresh mode we never add new rows; every persisted entry is an existing identity.
        await SaveAsync(toPersist, newEntries, existingIds, context, cancellationToken, projectRoot);

        foreach (var entry in newEntries)
            entry.IsUnavailable = entry.IsMissing(projectRoot);

        return new FileScanResult(newEntries, alreadyPresentIds);
    }

    /// <summary>
    /// Extracts filesystem metadata for the given file, attempts to extract media metadata with FFprobe,
    /// and matches the result against an existing <see cref="FileEntry"/> keyed by path.
    /// Preserves the identity of any existing record and updates it in place.
    /// </summary>
    private async Task<FileEntry?> ProcessFileAsync(
        string filePath,
        CancellationToken cancellationToken,
        Dictionary<string, FileEntry> existingByPath,
        string? ffprobePath)
    {
        // The existing record (if any) was prefetched once per scan and looked up in memory,
        // so there is no per-file database access. Normalize to match the original path-comparison
        // behavior (existing.FilePath is already normalized, so this is idempotent).
        existingByPath.TryGetValue(NormalizePath(filePath), out var existing);

        var info = await GetFileMetadataAsync(filePath, cancellationToken);

        var entry = existing ?? new FileEntry
        {
            // Preserve the database identity of any existing record.
            Id = existing?.Id ?? Guid.NewGuid(),
        };

        entry.FileName = Path.GetFileName(filePath);
        entry.FilePath = info.AbsolutePath;
        entry.FileSize = info.FileSize;
        entry.LastModifiedUtc = info.LastModifiedUtc;

        var media = await GetMediaMetadataAsync(filePath, ffprobePath, cancellationToken);
        entry.Duration = media?.Duration;
        entry.Width = media?.Width;
        entry.Height = media?.Height;
        entry.Codec = media?.Codec;

        return entry;
    }

    // Recursively enumerate supported video files, skipping reparse points to avoid infinite loops.
    private static IEnumerable<string> EnumerateVideoFiles(string rootPath, CancellationToken cancellationToken)
    {
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = stack.Pop();

            string[] subDirs, files;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir).ToArray();
                files = Directory.EnumerateFiles(currentDir).ToArray();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                continue; // Inaccessible directory: skip and keep scanning.
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!SupportedVideoExtensions.Contains(Path.GetExtension(file)))
                    continue;

                // Skip reparse-point files (symlinks) to avoid loop risk.
                try
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch { /* include the file even if attributes can't be read */ }

                yield return file;
            }

            foreach (var dir in subDirs)
            {
                // Do not descend into directory reparse points (junctions/symlinks).
                try
                {
                    if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                        continue;
                }
                catch { /* still descend if attributes can't be read */ }

                stack.Push(dir);
            }
        }
    }

    // Collect filesystem metadata using filesystem APIs (no shell commands).
    private static Task<FilesystemMetadata> GetFileMetadataAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var info = new FileInfo(filePath);
        return Task.Run(() => new FilesystemMetadata
        {
            AbsolutePath = info.FullName,
            FileSize = info.Length,
            LastModifiedUtc = info.LastWriteTimeUtc,
        }, cancellationToken);
    }

    // Attempt to extract media metadata via an external ffprobe process.
    // Returns null (and logs) if ffprobe is unavailable or fails for this file.
    // The ffprobe path is resolved once per scan and passed in.
    private async Task<MediaMetadata?> GetMediaMetadataAsync(string filePath, string? ffprobePath, CancellationToken cancellationToken)
    {
        if (ffprobePath is null)
        {
            _logger.LogWarning("ffprobe was not found; media metadata will be left null for {FilePath}.", filePath);
            return null;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffprobePath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,   // no console window on Windows
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };

            // JSON output, only the first video stream, to keep output small.
            psi.ArgumentList.Add("-v"); psi.ArgumentList.Add("quiet");
            psi.ArgumentList.Add("-print_format"); psi.ArgumentList.Add("json");
            psi.ArgumentList.Add("-show_format");
            psi.ArgumentList.Add("-show_streams");
            psi.ArgumentList.Add("-select_streams"); psi.ArgumentList.Add("v:0");
            psi.ArgumentList.Add(filePath);

            using var process = new Process { StartInfo = psi };
            process.Start();

            // Read stdout/stderr asynchronously so the pipes never block.
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

            // Enforce a per-file timeout so a stuck ffprobe can't hang the scan.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                if (cancellationToken.IsCancellationRequested)
                    throw; // Propagate real cancellation.
                try { process.Kill(entireProcessTree: true); } catch { /* ignore */ }
                _logger.LogWarning("ffprobe timed out for {FilePath}.", filePath);
                return null;
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("ffprobe exited {ExitCode} for {FilePath}. stderr: {Stderr}",
                    process.ExitCode, filePath, stderr);
                return null;
            }

            return ParseFfprobeOutput(stdout);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Any per-file failure must not abort the whole scan.
            _logger.LogWarning(ex, "ffprobe failed for {FilePath}.", filePath);
            return null;
        }
    }

    // Parse ffprobe JSON output into media metadata, or null if unparseable.
    private static MediaMetadata? ParseFfprobeOutput(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var metadata = new MediaMetadata();

            // Duration comes from the format section.
            if (root.TryGetProperty("format", out var format) &&
                format.TryGetProperty(DurationKey, out var durationEl) &&
                double.TryParse(durationEl.GetString(),
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds))
            {
                metadata.Duration = TimeSpan.FromSeconds(seconds);
            }

            // Width/height/codec come from the first video stream.
            if (root.TryGetProperty("streams", out var streams) &&
                streams.ValueKind == JsonValueKind.Array &&
                streams.GetArrayLength() > 0)
            {
                var video = streams[0];
                if (video.TryGetProperty("width", out var w) && w.TryGetInt32(out var width))
                    metadata.Width = width;
                if (video.TryGetProperty("height", out var h) && h.TryGetInt32(out var height))
                    metadata.Height = height;
                if (video.TryGetProperty(CodecKey, out var codec) && codec.ValueKind == JsonValueKind.String)
                    metadata.Codec = codec.GetString();
            }

            return metadata;
        }
        catch (JsonException)
        {
            return null; // Malformed output: treat metadata as unavailable.
        }
    }

    // Locate the ffprobe executable: explicit FFPROBE_PATH env var first, then PATH.
    private static string? FindFfprobe()
    {
        var envPath = Environment.GetEnvironmentVariable("FFPROBE_PATH");
        if (!string.IsNullOrWhiteSpace(envPath) && File.Exists(envPath))
            return envPath;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var exeName = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch { /* ignore malformed PATH entries */ }
        }

        return null;
    }

    // Persist all discovered/updated entries in a single SaveChanges call.
    //
    // `toPersist` contains every entry that must be written this scan: genuinely new rows
    // (added) plus existing rows whose metadata was refreshed (updated in place). Passing both
    // into one call guarantees the re-scan of an already-present file actually persists its new
    // metadata instead of being dropped by an empty `newEntries` guard.
    //
    // `newEntries` is the subset that is truly new (added), used only to stamp `IsUnavailable`.
    // The existingIds set is prefetched once per scan, so this performs no per-file
    // database access. Add vs Update is distinguished in memory, which preserves the
    // SaveAsync identity contract (Update() on a new row would otherwise throw).
    private async Task SaveAsync(
        IReadOnlyList<FileEntry> toPersist,
        IReadOnlyList<FileEntry> newEntries,
        HashSet<Guid> existingIds,
        ProductionContext context,
        CancellationToken cancellationToken,
        string? projectRoot = null)
    {
        foreach (var entry in toPersist)
        {
            if (existingIds.Contains(entry.Id))
                context.FileEntries.Update(entry);
            else
                context.FileEntries.Add(entry);

            // Populate the relative-hint so the clip resolves relative to the project file even
            // if the project (with its media) is moved elsewhere. Only hint when the resolved
            // path stays inside the project root; otherwise keep the absolute fallback.
            _pathResolver.UpdateRelativeHint(entry, projectRoot);
        }

        // Only genuinely new rows need the "is this file on disk?" flag; refreshed rows already
        // carry a correct value from the main loop.
        foreach (var entry in newEntries)
            entry.IsUnavailable = entry.IsMissing(projectRoot);

        await context.SaveChangesAsync(cancellationToken);
    }

    // Normalize a path for consistent matching against the stored FilePath.
    private static string NormalizePath(string path) => Path.GetFullPath(path);
}

// Internal carrier for filesystem metadata collected via filesystem APIs.
internal sealed class FilesystemMetadata
{
    public string AbsolutePath { get; init; } = string.Empty;
    public long FileSize { get; init; }
    public DateTime LastModifiedUtc { get; init; }
}

// Internal carrier for media metadata extracted via ffprobe.
internal sealed class MediaMetadata
{
    public TimeSpan? Duration { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Codec { get; set; }
}





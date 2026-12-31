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
    private static StringComparer MediaPathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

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
    private const int MaxProbeOutputCharacters = 1_048_576;

    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly ILogger<FileScannerService> _logger;
    private readonly PathResolver _pathResolver;
    private readonly TimeSpan _probeTimeout;
 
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
        : this(dbOptions, logger, pathResolver, TimeSpan.FromSeconds(30))
    {
    }

    internal FileScannerService(DbContextOptions<ProductionContext> dbOptions,
        ILogger<FileScannerService> logger, PathResolver pathResolver, TimeSpan probeTimeout)
     {
         _dbOptions = dbOptions;
         _logger = logger;
         _pathResolver = pathResolver;
        _probeTimeout = probeTimeout > TimeSpan.Zero
            ? probeTimeout
            : throw new ArgumentOutOfRangeException(nameof(probeTimeout));
     }

    /// <inheritdoc />
    public Task<FileScanResult> ScanFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions,
        ScanMode mode = ScanMode.Add)
    {
        var requestedFiles = filePaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Path.GetFullPath)
            .Distinct(MediaPathComparer)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        // Add mode is reached only after the user selected these files in a picker or chose the
        // containing folder for a scan. Treat that explicit selection as approval for each parent.
        // Refresh mode must rely on prior approval and must not grant itself new access.
        if (mode == ScanMode.Add)
        {
            foreach (var path in requestedFiles)
                _pathResolver.AccessPolicy.ApproveFile(path, projectRoot);
        }

        if (mode == ScanMode.Refresh)
            return ScanFilesCoreAsync(requestedFiles, cancellationToken, projectRoot, databaseOptions, mode);

        var files = requestedFiles
            .Where(path => SupportedVideoExtensions.Contains(Path.GetExtension(path)))
            .Where(path => _pathResolver.IsApprovedAndSafe(path, projectRoot))
            .Where(_pathResolver.FileSystem.FileExists)
            .ToArray();

        return ScanFilesCoreAsync(files, cancellationToken, projectRoot, databaseOptions);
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
            UpdateAvailability(entry, projectRoot);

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
        var probeOutcomes = new Dictionary<Guid, ProbeOutcome>();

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
        var requested = files.ToHashSet(MediaPathComparer);
        var existingIds = new HashSet<Guid>();
        var existingByPath = new Dictionary<string, FileEntry>(MediaPathComparer);
        await foreach (var existing in context.FileEntries.AsNoTracking().OrderBy(entry => entry.Id)
                           .AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            if (requested.Contains(existing.FilePath))
            {
                existingIds.Add(existing.Id);
                existingByPath.TryAdd(existing.FilePath, existing);
            }
        }

        foreach (var storedPath in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            existingByPath.TryGetValue(storedPath, out var existing);
            var file = storedPath;
            if (mode == ScanMode.Refresh)
            {
                if (existing is null)
                    continue;
                var resolution = _pathResolver.Resolve(existing, projectRoot);
                if (!resolution.Exists)
                    continue;
                file = resolution.ResolvedPath;
            }

            if (!SupportedVideoExtensions.Contains(Path.GetExtension(file))
                || !_pathResolver.IsApprovedAndSafe(file, projectRoot))
                continue;

            var (entry, probeOutcome) = await ProcessFileAsync(file, cancellationToken, existing, ffprobePath,
                updatePath: mode == ScanMode.Add);

            if (entry is null)
                continue;
            probeOutcomes[entry.Id] = probeOutcome;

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
        await SaveAsync(toPersist, newEntries, existingIds, context, cancellationToken, projectRoot,
            updatePaths: mode == ScanMode.Add);

        foreach (var entry in newEntries)
            UpdateAvailability(entry, projectRoot);

        var staleMetadataIds = toPersist.Where(entry => entry.IsMetadataStale).Select(entry => entry.Id).ToList();
        var measuredMetadataIds = toPersist.Where(entry => entry.MetadataMeasuredSuccessfully)
            .Select(entry => entry.Id).ToList();
        return new FileScanResult(newEntries, alreadyPresentIds, staleMetadataIds, measuredMetadataIds,
            probeOutcomes);
    }

    /// <summary>
    /// Extracts filesystem metadata for the given file, attempts to extract media metadata with FFprobe,
    /// and matches the result against an existing <see cref="FileEntry"/> keyed by path.
    /// Preserves the identity of any existing record and updates it in place.
    /// </summary>
    private async Task<(FileEntry? Entry, ProbeOutcome Outcome)> ProcessFileAsync(
        string filePath,
        CancellationToken cancellationToken,
        FileEntry? existing,
        string? ffprobePath, bool updatePath)
    {
        var info = await GetFileMetadataAsync(filePath, cancellationToken);
        var unchanged = existing?.MatchesFileFingerprint(info.FileSize, info.LastModifiedUtc) == true;

        var entry = existing ?? new FileEntry
        {
            // Preserve the database identity of any existing record.
            Id = existing?.Id ?? Guid.NewGuid(),
        };

        if (updatePath)
        {
            entry.FileName = Path.GetFileName(filePath);
            entry.FilePath = info.AbsolutePath;
        }
        entry.FileSize = info.FileSize;
        entry.LastModifiedUtc = info.LastModifiedUtc;

        var probeResult = await GetMediaMetadataAsync(filePath, ffprobePath, cancellationToken);
        var media = probeResult.Metadata;
        if (media is not null)
        {
            entry.IsMetadataStale = false;
            entry.MetadataMeasuredSuccessfully = true;
            entry.Duration = media.Duration;
            entry.Width = media.Width;
            entry.Height = media.Height;
            entry.Codec = media.Codec;
        }
        else if (!unchanged)
        {
            entry.IsMetadataStale = false;
            entry.MetadataMeasuredSuccessfully = false;
            // Metadata from a replaced file must not be carried forward when measurement fails.
            entry.ClearProbeMetadata();
        }
        else
        {
            entry.IsMetadataStale = true;
            entry.MetadataMeasuredSuccessfully = false;
        }
        // On an unchanged file, retain the last known metadata when probing is unavailable or
        // fails. This avoids destroying useful values during a refresh on a machine without ffprobe.

        return (entry, probeResult.Outcome);
    }

    // Collect filesystem metadata using filesystem APIs (no shell commands).
    private Task<FilesystemMetadata> GetFileMetadataAsync(string filePath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.Run(() =>
        {
            var metadata = _pathResolver.FileSystem.GetMetadata(filePath);
            return new FilesystemMetadata
            {
                AbsolutePath = Path.GetFullPath(filePath),
                FileSize = metadata.Length,
                LastModifiedUtc = metadata.LastWriteTimeUtc,
            };
        }, cancellationToken);
    }

    // Attempt to extract media metadata via an external ffprobe process. Keep the outcome separate
    // so callers can report unavailable, timeout, invalid output and process failures distinctly.
    // The ffprobe path is resolved once per scan and passed in.
    private async Task<ProbeResult> GetMediaMetadataAsync(string filePath, string? ffprobePath,
        CancellationToken cancellationToken)
    {
        if (ffprobePath is null)
        {
            _logger.LogWarning("ffprobe was not found; metadata was unavailable for {FileName}.", Path.GetFileName(filePath));
            return new ProbeResult(ProbeOutcome.Unavailable, null);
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
            // A file with a video extension can contain a playlist or another input format.
            // Limit probing to local files and the container formats supported by the scanner.
            psi.ArgumentList.Add("-protocol_whitelist"); psi.ArgumentList.Add("file");
            psi.ArgumentList.Add("-format_whitelist"); psi.ArgumentList.Add("mov,matroska,webm,avi,mxf");
            psi.ArgumentList.Add(filePath);

            using var process = new Process { StartInfo = psi };
            process.Start();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_probeTimeout);
            var stdoutTask = ReadBoundedOutputAsync(process.StandardOutput, timeoutCts.Token);
            var stderrTask = ReadBoundedOutputAsync(process.StandardError, timeoutCts.Token);
            var outputTask = Task.WhenAll(stdoutTask, stderrTask);
            BoundedOutput[] outputs;
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
                outputs = await outputTask.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                await TerminateAndObserveAsync(process, outputTask);
                cancellationToken.ThrowIfCancellationRequested();
                _logger.LogWarning("ffprobe timed out for {FileName}.", Path.GetFileName(filePath));
                return new ProbeResult(ProbeOutcome.TimedOut, null);
            }

            if (outputs[0].WasTruncated || outputs[1].WasTruncated)
            {
                _logger.LogWarning("ffprobe output exceeded the supported size for {FileName}.",
                    Path.GetFileName(filePath));
                return new ProbeResult(ProbeOutcome.InvalidOutput, null);
            }

            if (process.ExitCode != 0)
            {
                _logger.LogWarning("ffprobe exited with code {ExitCode} for {FileName}.",
                    process.ExitCode, Path.GetFileName(filePath));
                return new ProbeResult(ProbeOutcome.Failed, null);
            }

            var metadata = ParseFfprobeOutput(outputs[0].Text);
            return metadata is null
                ? new ProbeResult(ProbeOutcome.InvalidOutput, null)
                : new ProbeResult(ProbeOutcome.Succeeded, metadata);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Any per-file failure must not abort the whole scan.
            _logger.LogWarning("ffprobe failed for {FileName} ({ExceptionType}).",
                Path.GetFileName(filePath), ex.GetType().Name);
            return new ProbeResult(ProbeOutcome.Failed, null);
        }
    }

    private sealed record ProbeResult(ProbeOutcome Outcome, MediaMetadata? Metadata);

    internal sealed record BoundedOutput(string Text, bool WasTruncated);

    internal static async Task<BoundedOutput> ReadBoundedOutputAsync(StreamReader reader,
        CancellationToken cancellationToken)
    {
        var buffer = new char[8192];
        var output = new System.Text.StringBuilder();
        var wasTruncated = false;
        while (true)
        {
            var count = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (count == 0)
                break;

            var remaining = MaxProbeOutputCharacters - output.Length;
            if (remaining > 0)
                output.Append(buffer, 0, Math.Min(remaining, count));
            if (count > remaining)
                wasTruncated = true;
        }

        return new BoundedOutput(output.ToString(), wasTruncated);
    }

    private static async Task TerminateAndObserveAsync(Process process, Task outputTask)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) { } // The process exited before termination.
        catch (System.ComponentModel.Win32Exception) { } // Cleanup must stay bounded.

        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(cleanup.Token), outputTask)
                .WaitAsync(cleanup.Token);
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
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
        if (!string.IsNullOrWhiteSpace(envPath) && Path.IsPathFullyQualified(envPath) && File.Exists(envPath))
            return envPath;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var exeName = OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe";

        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var pathDirectory = dir.Trim();
                if (!Path.IsPathFullyQualified(pathDirectory))
                    continue;
                var absoluteDirectory = Path.GetFullPath(pathDirectory);
                var candidate = Path.Combine(absoluteDirectory, exeName);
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
        string? projectRoot, bool updatePaths)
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
            if (updatePaths)
                _pathResolver.UpdateRelativeHint(entry, projectRoot);
        }

        // Only genuinely new rows need the "is this file on disk?" flag; refreshed rows already
        // carry a correct value from the main loop.
        foreach (var entry in newEntries)
            UpdateAvailability(entry, projectRoot);

        await context.SaveChangesAsync(cancellationToken);
    }

    private void UpdateAvailability(FileEntry entry, string? projectRoot)
    {
        var resolution = _pathResolver.Resolve(entry, projectRoot);
        entry.IsUnavailable = !resolution.Exists;
        entry.IsAccessBlocked = resolution.IsAccessBlocked;
        entry.IsAmbiguous = resolution.IsAmbiguous;
    }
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





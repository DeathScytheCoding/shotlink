using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Projects;

namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Writes a custom, fully Shotlink-owned JSON bin manifest — the recommended primary export format.
/// Each <see cref="ExportableShot"/> becomes a named "bin" ("bins") whose clips are recorded as
/// external media references (absolute paths, never embedded media). The result is deterministic,
/// pretty-printed, diffable, and unit-testable byte-for-byte.
///
/// The manifest mirrors the external-reference behavior of a Resolve <c>.drb</c> bin: it carries bin
/// structure and clip metadata by path, with no timeline and no embedded media. The JSON shape is:
/// <code>
/// {
///   "shotlinkBinManifest": "1.0",
///   "project": { "name": "...", "id": "..." },
///   "bins": [
///     {
///       "name": "Shot 01",
///       "notes": "...",
///       "clips": [
///         { "clipId": "...", "fileName": "C0001.mov", "path": "C:/abs/path/C0001.mov",
///           "missing": false, "durationSec": 12.5, "width": 3840, "height": 2160,
///           "codec": "H265", "bytes": 1048576 }
///       ]
///     }
///   ]
/// }
/// </code>
/// </summary>
public sealed class ShotlinkBinManifestExporter : IProjectFormatExporter
{
    /// <summary>The manifest format version carried in the <c>shotlinkBinManifest</c> top-level key.</summary>
    public const string ManifestVersion = "1.0";

    private readonly ILogger<ShotlinkBinManifestExporter> _logger;
    private readonly IProjectService? _projectService;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShotlinkBinManifestExporter"/> class.
    /// </summary>
    /// <param name="logger">Diagnostic logger for write failures.</param>
    /// <param name="projectService">
    /// Owns the active project session. Used only to populate the manifest's <c>project</c> block
    /// (<c>name</c>/<c>id</c>) from the active session. Optional so tests can construct the exporter
    /// without a container; when the active session is absent the project block is emitted empty.
    /// </param>
    public ShotlinkBinManifestExporter(
        ILogger<ShotlinkBinManifestExporter>? logger,
        IProjectService? projectService = null)
    {
        _logger = logger ?? NullLogger<ShotlinkBinManifestExporter>.Instance;
        _projectService = projectService;
    }

    /// <inheritdoc />
    public string Name => "Shotlink Bin Manifest (.json)";

    /// <inheritdoc />
    public string DefaultExtension => ".json";

    /// <inheritdoc />
    public bool SupportsSaveDialog => true;

    /// <inheritdoc />
    public async Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        IProgress<int>? progress = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReportProgress(progress, 0);

        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("An output file path is required.", nameof(destinationPath));

        var document = BuildDocument(shots, _projectService);

        var destinationFullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(destinationFullPath);
        // GetDirectoryName returns null only when a path has no directory component, which cannot
        // happen for an absolute path from GetFullPath. Fall back to the current directory so the
        // temp file (and the null check above) always resolve to a concrete, non-null folder.
        if (string.IsNullOrWhiteSpace(directory))
            directory = Directory.GetCurrentDirectory();
        Directory.CreateDirectory(directory);

        // Write to a uniquely named temp file in the destination directory, then replace the
        // destination only after the write fully succeeds. Overwriting the manifest in place would
        // truncate it before the write completes, so a disk/IO failure could destroy the previous
        // export and leave invalid JSON — even though the overwrite prompt promised to preserve it.
        // On any failure the temp file is deleted and the existing manifest is left untouched.
        var tempPath = Path.Combine(directory, Path.GetFileName(destinationFullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            await File.WriteAllTextAsync(tempPath, document, cancellationToken);

            // Replace the destination (new or existing) atomically only once the temp file is complete.
            File.Move(tempPath, destinationFullPath, overwrite: true);
            tempPath = string.Empty; // ownership transferred; nothing to clean up
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempPath))
            {
                try { File.Delete(tempPath); }
                catch { /* Best-effort cleanup of a failed temp file; the destination is already intact. */ }
            }
        }

        // Report completion only when the write actually succeeded.
        ReportProgress(progress, 100);
        cancellationToken.ThrowIfCancellationRequested();

        var missing = shots.Sum(s => s.Clips.Count(c => c.IsMissing));

        return new ProjectExportResult
        {
            DestinationPath = destinationPath,
            IsFolder = false,
            ExportedCount = shots.Count,
            MissingCount = missing,
            ErrorsCount = 0,
            Errors = Array.Empty<string>(),
        };
    }

    /// <summary>
    /// Builds the manifest document from the shots. Bins are emitted in the stored shot order (Shot.Order) produced by
    /// <see cref="ExportQuery"/> , and each bin's clips are already ordered by link
    /// order, so the serialized JSON is stable across runs.
    /// </summary>
    private static string BuildDocument(
        IReadOnlyList<ExportableShot> shots,
        IProjectService? projectService)
    {
        var bins = new List<BinNode>(shots.Count);
        foreach (var shot in shots)
        {
            var clips = new List<ClipNode>(shot.Clips.Count);
            foreach (var clip in shot.Clips)
            {
                clips.Add(new ClipNode
                {
                    ClipId = clip.ClipId.ToString(),
                    FileName = clip.FileName,
                    // Normalize separators to forward slashes so the manifest is portable and matches
                    // the documented example regardless of host OS path style.
                    Path = clip.ResolvedPath.Replace('\\', '/'),
                    Missing = clip.IsMissing,
                    DurationSec = clip.Duration?.TotalSeconds,
                    Width = clip.Width,
                    Height = clip.Height,
                    Codec = clip.Codec,
                    FileSize = clip.FileSize,
                });
            }

            bins.Add(new BinNode
            {
                Name = shot.Name,
                Notes = shot.Notes,
                Clips = clips,
            });
        }

        var document = new ManifestDocument
        {
            Project = BuildProjectInfo(projectService),
            Bins = bins,
        };

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
        };

        return JsonSerializer.Serialize(document, options);
    }
/// <summary>
/// Builds the manifest's <c>project</c> block from the active session's name and id, falling
/// back to empty values when no project is open.
/// </summary>
private static ProjectInfo BuildProjectInfo(IProjectService? projectService)
{
    var session = projectService?.ActiveProject;
    return new ProjectInfo
    {
        Name = session?.Name ?? string.Empty,
        Id = session?.ProjectId.ToString() ?? string.Empty,
    };
}

    private static void ReportProgress(IProgress<int>? progress, int percent)
    {
        progress?.Report(Math.Clamp(percent, 0, 100));
    }

    /// <summary>Root of the serialized manifest: version, project identity, and bins.</summary>
    private sealed class ManifestDocument
    {
        [JsonPropertyName("shotlinkBinManifest")]
        public string Version { get; init; } = ManifestVersion;

        [JsonPropertyName("project")]
        public ProjectInfo Project { get; init; } = new();

        [JsonPropertyName("bins")]
        public IReadOnlyList<BinNode> Bins { get; init; } = Array.Empty<BinNode>();
    }

    /// <summary>Project identity block recorded at the top of the manifest.</summary>
    private sealed class ProjectInfo
    {
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("id")]
        public string Id { get; init; } = string.Empty;
    }

    /// <summary>A single shot rendered as a named bin with its clips.</summary>
    private sealed class BinNode
    {
        [JsonPropertyName("name")]
        public string Name { get; init; } = string.Empty;

        [JsonPropertyName("notes")]
        public string? Notes { get; init; }

        [JsonPropertyName("clips")]
        public IReadOnlyList<ClipNode> Clips { get; init; } = Array.Empty<ClipNode>();
    }

    /// <summary>A single clip rendered as an external media reference.</summary>
    private sealed class ClipNode
    {
        [JsonPropertyName("clipId")]
        public string ClipId { get; init; } = string.Empty;

        [JsonPropertyName("fileName")]
        public string FileName { get; init; } = string.Empty;

        [JsonPropertyName("path")]
        public string Path { get; init; } = string.Empty;

        [JsonPropertyName("missing")]
        public bool Missing { get; init; }

        [JsonPropertyName("durationSec")]
        public double? DurationSec { get; init; }

        [JsonPropertyName("width")]
        public int? Width { get; init; }

        [JsonPropertyName("height")]
        public int? Height { get; init; }

        [JsonPropertyName("codec")]
        public string? Codec { get; init; }

        [JsonPropertyName("bytes")]
        public long FileSize { get; init; }
    }
}

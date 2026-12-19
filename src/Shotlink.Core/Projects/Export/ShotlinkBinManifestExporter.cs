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
///   "shotlinkBinManifest": "2.1",
///   "privacy": "sharing",
///   "project": { "name": "...", "id": "..." },
///   "bins": [
///     {
///       "name": "Shot 01",
///       "notes": null,
///       "clips": [
///         { "clipId": "...", "fileName": "C0001.mov", "path": "media/C0001.mov",
///           "pathRedacted": false, "missing": false, "accessBlocked": false, "ambiguous": false,
///           "durationSec": 12.5, "width": 3840, "height": 2160,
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
    public const string ManifestVersion = "2.1";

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
    public Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        IProgress<int>? progress = null) =>
        ExportWithPrivacyAsync(shots, destinationPath, cancellationToken, ManifestPrivacyMode.Sharing,
            _projectService?.ActiveProject?.ProjectRoot, progress);

    /// <summary>Exports with an explicit privacy preset and the active project's media root.</summary>
    public async Task<ProjectExportResult> ExportWithPrivacyAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        ManifestPrivacyMode privacyMode,
        string? projectRoot,
        IProgress<int>? progress = null,
        ManifestProjectIdentity? projectIdentity = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReportProgress(progress, 0);

        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("An output file path is required.", nameof(destinationPath));

        var project = BuildProjectInfo(_projectService, projectIdentity);
        var document = await Task.Run(() => BuildDocument(shots, project, privacyMode,
            projectRoot, cancellationToken), cancellationToken);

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
            cancellationToken.ThrowIfCancellationRequested();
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
        ProjectInfo project,
        ManifestPrivacyMode privacyMode,
        string? projectRoot,
        CancellationToken cancellationToken)
    {
        var bins = new List<BinNode>(shots.Count);
        foreach (var shot in shots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var clips = new List<ClipNode>(shot.Clips.Count);
            foreach (var clip in shot.Clips)
            {
                cancellationToken.ThrowIfCancellationRequested();
                clips.Add(new ClipNode
                {
                    ClipId = clip.ClipId.ToString(),
                    FileName = clip.FileName,
                    Path = privacyMode == ManifestPrivacyMode.Full
                        ? clip.ResolvedPath.Replace('\\', '/')
                        : clip.IsAccessBlocked || clip.IsAmbiguous
                            ? null : TryMakeRelative(clip.ResolvedPath, projectRoot),
                    PathRedacted = privacyMode == ManifestPrivacyMode.Sharing
                        && (clip.IsAccessBlocked || clip.IsAmbiguous || !IsWithinRoot(clip.ResolvedPath, projectRoot)),
                    Missing = clip.IsMissing,
                    AccessBlocked = clip.IsAccessBlocked,
                    Ambiguous = clip.IsAmbiguous,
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
                Notes = privacyMode == ManifestPrivacyMode.Full ? shot.Notes : null,
                Clips = clips,
            });
        }

        var document = new ManifestDocument
        {
            Project = project,
            Privacy = privacyMode == ManifestPrivacyMode.Sharing ? "sharing" : "full",
            Bins = bins,
        };

        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
        };

        return JsonSerializer.Serialize(document, options);
    }

    private static string? TryMakeRelative(string path, string? root) => IsWithinRoot(path, root)
        ? Path.GetRelativePath(Path.GetFullPath(root!), Path.GetFullPath(path)).Replace('\\', '/')
        : null;

    private static bool IsWithinRoot(string path, string? root)
    {
        if (string.IsNullOrWhiteSpace(root))
            return false;
        try
        {
            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var fullPath = Path.GetFullPath(path);
            return fullPath.StartsWith(fullRoot, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
/// <summary>
/// Builds the manifest's <c>project</c> block from the active session's name and id, falling
/// back to empty values when no project is open.
/// </summary>
private static ProjectInfo BuildProjectInfo(IProjectService? projectService, ManifestProjectIdentity? projectIdentity)
{
    if (projectIdentity is not null)
        return new ProjectInfo { Name = projectIdentity.Name, Id = projectIdentity.Id };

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

        [JsonPropertyName("privacy")]
        public string Privacy { get; init; } = "full";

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
        public string? Path { get; init; }

        [JsonPropertyName("pathRedacted")]
        public bool PathRedacted { get; init; }

        [JsonPropertyName("missing")]
        public bool Missing { get; init; }

        [JsonPropertyName("accessBlocked")]
        public bool AccessBlocked { get; init; }

        [JsonPropertyName("ambiguous")]
        public bool Ambiguous { get; init; }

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

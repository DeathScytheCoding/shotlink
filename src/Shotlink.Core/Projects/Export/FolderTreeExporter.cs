using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Writes a portable folder tree: one per-shot folder beneath a root folder, each holding the
/// clipped media copied from its resolved path. This is the lowest-risk, Resolve-compatible format
/// (Resolve imports the folder structure as bins via "Add Folder to Media Pool"), and it works
/// today with no Resolve dependency.
///
/// It mirrors <see cref="Projects.ClipFolderExporter.ExportAsync"/>'s behavior — the same per-shot
/// folder naming (trimmed shot name, falling back to the shot id, sanitized for the host filesystem),
/// missing-media skip-and-count, never-overwrite of an existing root, per-file failure recording, and
/// 0→100% progress reporting — but operates on the already-loaded <see cref="ExportableShot"/> model
/// rather than re-reading the store. The store-based <see cref="Projects.ClipFolderExporter"/> is left
/// untouched so the existing "Copy to Folders" workflow is unaffected.
/// </summary>
public sealed class FolderTreeExporter : IProjectFormatExporter
{
    private readonly ILogger<FolderTreeExporter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderTreeExporter"/> class.
    /// </summary>
    /// <param name="logger">Diagnostic logger for copy failures.</param>
    public FolderTreeExporter(ILogger<FolderTreeExporter>? logger)
    {
        _logger = logger ?? NullLogger<FolderTreeExporter>.Instance;
    }

    /// <inheritdoc />
    public string Name => "Folder Tree";

    /// <inheritdoc />
    // A folder tree produces a root folder rather than a single file, so there is no default extension.
    public string DefaultExtension => string.Empty;

    /// <inheritdoc />
    public bool SupportsSaveDialog => false;

    /// <inheritdoc />
    public async Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        IProgress<int>? progress = null)
    {
        // Normalize the destination root so trailing separators do not create empty path segments.
        var root = Path.GetFullPath(destinationPath.TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        cancellationToken.ThrowIfCancellationRequested();
        ReportProgress(progress, 0, 0);

        var errors = new List<string>();
        var copied = 0;
        var missing = 0;

        // Every clip link is work, so the progress bar advances even when a clip's media is absent.
        var total = shots.Sum(s => s.Clips.Count);
        var processed = 0;

        foreach (var shot in shots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var folder = Path.Combine(root, SubfolderName(shot));
            Directory.CreateDirectory(folder);

            foreach (var clip in shot.Clips)
            {
                if (clip.IsMissing)
                {
                    missing++;
                    processed++;
                    ReportProgress(progress, processed, total);
                    continue;
                }

                try
                {
                    var destination = Path.Combine(folder, Path.GetFileName(clip.ResolvedPath));
                    File.Copy(clip.ResolvedPath, destination, overwrite: true);
                    copied++;
                }
                catch (Exception ex)
                {
                    errors.Add(FormatError(shot, ex));
                    _logger.LogError(ex, "Failed to export clip '{ClipPath}' for shot {ShotId}.", clip.ResolvedPath, shot.ShotId);
                }

                processed++;
                ReportProgress(progress, processed, total);
            }
        }

        // Ensure completion is reported even when there was nothing to copy.
        ReportProgress(progress, total, total);
        cancellationToken.ThrowIfCancellationRequested();

        return new ProjectExportResult
        {
            DestinationPath = root,
            IsFolder = true,
            ExportedCount = shots.Count,
            MissingCount = missing,
            ErrorsCount = errors.Count,
            Errors = errors,
        };
    }

    /// <summary>
    /// Computes the per-shot subfolder name: the trimmed shot name, or the shot id when the name is
    /// empty, sanitized with the same rule <see cref="Projects.ClipFolderExporter"/> uses.
    /// </summary>
    private static string SubfolderName(ExportableShot shot)
    {
        var name = (shot.Name ?? string.Empty).Trim();
        return string.IsNullOrEmpty(name) ? shot.ShotId.ToString() : Sanitize(name);
    }

    /// <summary>
    /// Builds a per-shot error message. Falls back to the shot id when the name is empty so the
    /// caller can always identify which shot failed to export.
    /// </summary>
    private static string FormatError(ExportableShot shot, Exception ex)
    {
        var label = string.IsNullOrWhiteSpace(shot.Name) ? shot.ShotId.ToString() : shot.Name;
        return $"Failed to export clip for shot {label}: {ex.Message}";
    }

    /// <summary>
    /// Replaces invalid filename characters with <c>_</c> and trims trailing dots and spaces — the
    /// same rule <see cref="Projects.ClipFolderExporter"/> applies so the subfolder name is always
    /// valid on the host filesystem.
    /// </summary>
    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        return name.Trim('.', ' ');
    }

    /// <summary>
    /// Reports progress as a percentage (0-100) of processed clip links. No-op when no progress sink
    /// is supplied or when the total work is unknown.
    /// </summary>
    private static void ReportProgress(IProgress<int>? progress, int processed, int total)
    {
        if (progress is null || total <= 0)
            return;

        var percent = Math.Clamp((processed * 100) / total, 0, 100);
        progress.Report(percent);
    }
}

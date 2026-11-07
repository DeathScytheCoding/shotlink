using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Projects.Export.Resolve;

namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Writes a byte-compatible DaVinci Resolve bin (<c>.drb</c>) for a project's shots.
///
/// Each <see cref="ExportableShot"/> becomes a per-shot media-pool folder cloned from a versioned
/// Resolve 21.1.1 template. The template is written verbatim except that each shot folder is
/// regenerated with fresh IDs and its clip payloads re-pointed at the resolved media paths. The
/// archive is a zip (the <c>.drb</c> on-disk container) whose per-shot folders are the only
/// generated content; the shared project/media-pool/root-bin nodes are copied from the template so
/// Resolve's internal ID graph stays consistent.
///
/// This exporter is not a gated stub — it produces a file Resolve 21.1.1 will accept.
/// </summary>
public sealed class ResolveBinExporter : IProjectFormatExporter
{
    private readonly ResolveDrbArchiveBuilder _builder;
    private readonly ILogger<ResolveBinExporter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResolveBinExporter"/> class.
    /// </summary>
    /// <param name="logger">Diagnostic logger for write failures.</param>
    public ResolveBinExporter(ILogger<ResolveBinExporter>? logger)
    {
        _builder = new ResolveDrbArchiveBuilder();
        _logger = logger ?? NullLogger<ResolveBinExporter>.Instance;
    }

    /// <inheritdoc />
    public string Name => "Resolve Bins (.drb)";

    /// <inheritdoc />
    public string DefaultExtension => ".drb";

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

        var fullDestination = Path.GetFullPath(destinationPath);
        if (!Path.GetExtension(fullDestination).Equals(DefaultExtension, StringComparison.OrdinalIgnoreCase))
            fullDestination += DefaultExtension;

        var directory = Path.GetDirectoryName(fullDestination);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var rootBinName = Path.GetFileNameWithoutExtension(fullDestination);

        // The archive assembly is pure CPU work; run it off the UI thread.
        var archiveBytes = await Task.Run(
            () => _builder.Build(shots, rootBinName), cancellationToken);

        var temporaryPath = fullDestination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, archiveBytes, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, fullDestination, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Resolve bin export failed for {Destination}.", fullDestination);
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            throw;
        }

        ReportProgress(progress, 100);

        var missing = shots.Sum(s => s.Clips.Count(c => c.IsMissing));

        return new ProjectExportResult
        {
            DestinationPath = fullDestination,
            IsFolder = false,
            ExportedCount = shots.Count,
            MissingCount = missing,
            ErrorsCount = 0,
            Errors = Array.Empty<string>(),
        };
    }

    private static void ReportProgress(IProgress<int>? progress, int percent)
    {
        progress?.Report(Math.Clamp(percent, 0, 100));
    }
}

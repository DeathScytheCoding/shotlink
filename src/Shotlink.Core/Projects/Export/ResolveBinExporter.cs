using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Gated stub for a native DaVinci Resolve bin (<c>.drb</c>) exporter.
///
/// The <c>.drb</c> internal schema is undocumented and has no verified public reverse engineering,
/// so a byte-compatible writer cannot be responsibly produced from verified knowledge. Per the
/// <c>resolve-drb-export.md</c> plan, native <c>.drb</c> authoring is a tracked future capability
/// gated on either (a) a verified <c>.drb</c> schema, or (b) a Resolve-side importer for the JSON
/// manifest. Until one of those exists, this class must NOT be shipped as "working".
///
/// It implements <see cref="IProjectFormatExporter"/> so it slots into the same DI collection and
/// dropdown as the working exporters; the single swap point for a real implementation is this class.
/// Invoking <see cref="ExportAsync"/> now always fails fast with a clear message rather than writing
/// a file Resolve would reject.
/// </summary>
public sealed class ResolveBinExporter : IProjectFormatExporter
{
    private readonly ILogger<ResolveBinExporter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResolveBinExporter"/> class.
    /// </summary>
    /// <param name="logger">Diagnostic logger for diagnostic tracing.</param>
    public ResolveBinExporter(ILogger<ResolveBinExporter>? logger)
    {
        _logger = logger ?? NullLogger<ResolveBinExporter>.Instance;
    }

    /// <inheritdoc />
    public string Name => "Resolve Bin (.drb)";

    /// <inheritdoc />
    public string DefaultExtension => ".drb";

    /// <inheritdoc />
    public bool SupportsSaveDialog => true;

    /// <inheritdoc />
    public Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        IProgress<int>? progress = null)
    {
        _logger.LogWarning(
            "Resolve bin (.drb) export is a gated stub and is not available. Destination: {Destination}",
            destinationPath);

        throw new NotSupportedException(
            "Native Resolve bin (.drb) export is a gated future capability and is not available yet. " +
            "The .drb internal schema is undocumented with no verified writer, so Shotlink cannot produce a " +
            "file Resolve will accept. Use the 'Shotlink Bin Manifest (.json)' or 'Folder Tree' format instead. " +
            "This exporter becomes a real implementation once a verified .drb schema or a Resolve-side JSON " +
            "importer is available.");
    }
}

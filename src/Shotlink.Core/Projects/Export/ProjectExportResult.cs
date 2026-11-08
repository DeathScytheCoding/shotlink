namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Format-neutral summary of an <see cref="IProjectFormatExporter.ExportAsync"/> run. Reports where
/// the artifact was written, how many shots were exported, how many clips were skipped because
/// their media was missing, and how many failed. Missing media is reported, never fatal; per-item
/// failures are recorded in <see cref="Errors"/>.
/// </summary>
public sealed class ProjectExportResult
{
    /// <summary>
    /// Gets the artifact the exporter wrote: the output file path (file formats) or the root
    /// folder (folder-tree formats).
    /// </summary>
    public required string DestinationPath { get; init; }

    /// <summary>
    /// Gets a value indicating whether <see cref="DestinationPath"/> is a root folder (folder-tree
    /// formats) rather than a single file.
    /// </summary>
    public bool IsFolder { get; init; }

    /// <summary>Gets the number of shots exported as bins.</summary>
    public int ExportedCount { get; init; }

    /// <summary>Gets the number of clips skipped because their source media was missing.</summary>
    public int MissingCount { get; init; }

    /// <summary>Gets the number of clips that failed to export for a reason other than missing media.</summary>
    public int ErrorsCount { get; init; }

    /// <summary>Gets per-clip error messages describing exports that failed.</summary>
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}

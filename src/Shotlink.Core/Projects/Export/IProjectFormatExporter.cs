namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Format-agnostic contract shared by every project exporter. An exporter renders the
/// <see cref="ExportableShot"/>/see cref="ExportableClip"/> model (a shot→bin→clip grouping with
/// external media references) into a concrete artifact — a JSON bin manifest, a folder tree, or a
/// native Resolve bin — behind one interface so the chosen format can be swapped without touching
/// the UI.
///
/// The model is timeline-free by construction, so no exporter can accidentally introduce a
/// timeline/sequence concept.
/// </summary>
public interface IProjectFormatExporter
{
    /// <summary>
    /// Gets the human-readable format name shown in the Export dropdown (e.g.
    /// <c>"Shotlink Bin Manifest (.json)"</c>).
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Gets the default file extension (including the leading dot) this format writes, or an empty
    /// string when the format produces a folder tree rather than a single file.
    /// </summary>
    string DefaultExtension { get; }

    /// <summary>
    /// Gets a value indicating whether the format targets a single file (so the UI should offer a
    /// save-file dialog) or a folder tree (so the UI should offer a folder dialog).
    /// </summary>
    bool SupportsSaveDialog { get; }

    /// <summary>
    /// Renders every shot as a bin under <paramref name="destinationPath"/> and returns a summary.
    ///
    /// For file formats <paramref name="destinationPath"/> is the output file path (the caller
    /// supplies the directory and extension); for folder-tree formats it is the root folder under
    /// which the per-shot folders are created.
    /// </summary>
    /// <param name="shots">The shots to export, already grouped and ordered by <see cref="ExportQuery"/>.</param>
    /// <param name="destinationPath">The output file path (file formats) or root folder (folder-tree formats).</param>
    /// <param name="cancellationToken">Token used to cancel the export.</param>
    /// <param name="progress">Optional progress sink advanced 0→100 across the export.</param>
    /// <returns>A <see cref="ProjectExportResult"/> summarizing the run.</returns>
    Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots,
        string destinationPath,
        CancellationToken cancellationToken,
        IProgress<int>? progress = null);
}

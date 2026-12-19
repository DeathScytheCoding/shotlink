namespace Shotlink.Core.Projects;

/// <summary>
/// Summary of a <see cref="ClipFolderExporter.ExportAsync"/> run. Reports how many clips were copied,
/// how many were skipped because their source media was missing, and how many failed to copy.
/// </summary>
public sealed class ClipExportResult
{
    /// <summary>The absolute folder the clips were copied into.</summary>
    public required string DestinationFolder { get; init; }

    /// <summary>The number of clips successfully copied into their shot's folder.</summary>
    public int CopiedCount { get; init; }

    /// <summary>The number of linked clips skipped because their source media was missing.</summary>
    public int MissingCount { get; init; }

    /// <summary>
    /// The number of clips whose destination basename already held a copied clip. Each such clip
    /// was written to a collision-safe, distinct path rather than overwriting the earlier clip, so
    /// no clip is discarded — this counts the ones that needed a renamed destination.
    /// </summary>
    public int CollisionsCount { get; init; }

    /// <summary>The number of clips that failed to copy for a reason other than missing media.</summary>
    public int ErrorsCount { get; init; }

    /// <summary>Per-shot error messages describing copies that failed.</summary>
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

    /// <summary>Number of linked clips left unprocessed after the user cancelled the copy.</summary>
    public int CancelledCount { get; init; }

    /// <summary>Whether this result describes a cancelled, partial export.</summary>
    public bool IsCancelled { get; init; }
}

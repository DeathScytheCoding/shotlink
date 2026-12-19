using System;
using System.Collections.Generic;

namespace Shotlink.Core.Services;

/// <summary>Outcome of the optional FFprobe attempt for one scanned media file.</summary>
public enum ProbeOutcome
{
    /// <summary>FFprobe returned valid, supported metadata.</summary>
    Succeeded,

    /// <summary>No FFprobe executable was configured or found.</summary>
    Unavailable,

    /// <summary>FFprobe exceeded the per-file timeout.</summary>
    TimedOut,

    /// <summary>FFprobe returned output that was malformed or exceeded supported bounds.</summary>
    InvalidOutput,

    /// <summary>FFprobe exited unsuccessfully or could not be started.</summary>
    Failed,
}

/// <summary>
/// The outcome of a <see cref="FileScannerService.ScanFilesAsync"/> call. It separates the
/// <see cref="FileEntry"/> records that were newly persisted (and should be added to the active
/// project) from the <see cref="AlreadyPresentIds"/> of records that already existed in the project
/// before the scan. When every requested file was already present, <see cref="NewEntries"/> is empty
/// so the caller can report a no-op instead of claiming it added files.
/// </summary>
public sealed class FileScanResult
{
    /// <summary>
    /// The <see cref="FileEntry"/> records that were newly persisted to the active project during
    /// the scan. This is the set the UI should add to the project's media list.
    /// </summary>
    public IReadOnlyList<Entities.FileEntry> NewEntries { get; }

    /// <summary>
    /// The database identities of the <see cref="FileEntry"/> records that already existed in the
    /// active project before the scan (matched by normalized absolute path). Their metadata is
    /// refreshed in place by the scan, but they are not "added".
    /// </summary>
    public IReadOnlyList<Guid> AlreadyPresentIds { get; }

    /// <summary>Identities whose previous metadata values were retained after an unsuccessful probe.</summary>
    public IReadOnlyList<Guid> StaleMetadataIds { get; }

    /// <summary>Identities for which a valid FFprobe response was obtained during this scan.</summary>
    public IReadOnlyList<Guid> MetadataMeasuredIds { get; }

    /// <summary>Probe outcomes keyed by the stable media-entry identity.</summary>
    public IReadOnlyDictionary<Guid, ProbeOutcome> ProbeOutcomes { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileScanResult"/> class.
    /// </summary>
    /// <param name="newEntries">The newly persisted entries.</param>
    /// <param name="alreadyPresentIds">The identities of entries that already existed in the project.</param>
    public FileScanResult(IReadOnlyList<Entities.FileEntry> newEntries, IReadOnlyList<Guid> alreadyPresentIds,
        IReadOnlyList<Guid>? staleMetadataIds = null, IReadOnlyList<Guid>? metadataMeasuredIds = null,
        IReadOnlyDictionary<Guid, ProbeOutcome>? probeOutcomes = null)
    {
        NewEntries = newEntries ?? Array.Empty<Entities.FileEntry>();
        AlreadyPresentIds = alreadyPresentIds ?? Array.Empty<Guid>();
        StaleMetadataIds = staleMetadataIds ?? Array.Empty<Guid>();
        MetadataMeasuredIds = metadataMeasuredIds ?? Array.Empty<Guid>();
        ProbeOutcomes = probeOutcomes ?? new Dictionary<Guid, ProbeOutcome>();
    }
}

using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Services;

/// <summary>
/// Service for discovering video files and scanning their metadata.
/// </summary>
public interface IFileScannerService
{
    /// <summary>Scans and persists only the selected video files to the active project database.</summary>
    /// <remarks>
    /// Files that already exist in the active project are refreshed in place but are NOT reported as
    /// newly added: <see cref="FileScanResult.NewEntries"/> contains only the newly persisted
    /// entries, and <see cref="FileScanResult.AlreadyPresentIds"/> lists the identities of the
    /// entries that were already present. This lets a caller treat re-adding an existing file as a
    /// no-op with a warning instead of silently updating it in place.
    /// </remarks>
    /// <param name="mode">
    /// Controls whether the scan adds new files (<see cref="ScanMode.Add"/>) or refreshes metadata
    /// for files already in the active project (<see cref="ScanMode.Refresh"/>). In both cases the
    /// returned <see cref="FileScanResult.NewEntries"/> holds only newly persisted entries; in
    /// refresh mode the caller treats every requested file as a metadata refresh rather than a
    /// new add.
    /// </param>
    Task<FileScanResult> ScanFilesAsync(
        IEnumerable<string> filePaths,
        CancellationToken cancellationToken,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions,
        ScanMode mode = ScanMode.Add);

    /// <summary>Loads media entries already saved in the specified project database.</summary>
    Task<IReadOnlyList<Entities.FileEntry>> LoadFilesAsync(
        DbContextOptions<ProductionContext> databaseOptions,
        string? projectRoot,
        CancellationToken cancellationToken = default);
}

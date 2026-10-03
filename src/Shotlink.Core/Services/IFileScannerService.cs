namespace Shotlink.Core.Services;

/// <summary>
/// Service for discovering video files and scanning their metadata.
/// </summary>
public interface IFileScannerService
{
    /// <summary>
    /// Scans a folder for video files, extracts metadata, and persists FileEntry records.
    /// </summary>
    /// <param name="folderPath">The absolute or relative path to the folder to scan.</param>
    /// <param name="cancellationToken">Token to cancel the scan.</param>
    /// <returns>The list of FileEntry records discovered or updated.</returns>
    Task<IReadOnlyList<Entities.FileEntry>> ScanFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default);
}

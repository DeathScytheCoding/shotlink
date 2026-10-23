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
    /// <param name="projectRoot">
    /// The active project's directory used as the base for the relative hint. When provided, each
    /// persisted FileEntry's <see cref="Entities.FileEntry.RelativePathHint"/> is populated so the
    /// clip resolves relative to the project file even if the project (with its media) is moved.
    /// </param>
    /// <returns>The list of FileEntry records discovered or updated.</returns>
    Task<IReadOnlyList<Entities.FileEntry>> ScanFolderAsync(
        string folderPath,
        CancellationToken cancellationToken = default,
        string? projectRoot = null);
}

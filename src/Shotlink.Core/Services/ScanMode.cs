namespace Shotlink.Core.Services;

/// <summary>
/// Controls whether <see cref="IFileScannerService.ScanFilesAsync"/> adds new files or refreshes
/// metadata for files that already exist in the active project.
/// </summary>
public enum ScanMode
{
    /// <summary>
    /// Adds the selected files as new media entries. Files that already exist in the project are
    /// refreshed in place (not re-added), and files that are genuinely new are persisted.
    /// </summary>
    Add = 0,

    /// <summary>
    /// Refreshes the media metadata of files that already exist in the active project. Files that
    /// are not already present are skipped (not added), so this never creates new rows.
    /// </summary>
    Refresh = 1,
}

namespace Shotlink.Core.Services;

/// <summary>
/// Service interface for managing shot lists.
/// </summary>
public interface IShotListService
{
    /// <summary>
    /// Loads a shot list from the specified file path.
    /// </summary>
    /// <param name="filePath">The path to the shot list file.</param>
    /// <returns>The loaded shot list.</returns>
    Task<Models.ShotList> LoadShotListAsync(string filePath);

    /// <summary>
    /// Saves the specified shot list to a file.
    /// </summary>
    /// <param name="shotList">The shot list to save.</param>
    /// <param name="filePath">The path to save to.</param>
    /// <returns>The path the shot list was saved to.</returns>
    Task<string> SaveShotListAsync(Models.ShotList shotList, string filePath);
}

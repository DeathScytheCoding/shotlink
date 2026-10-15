namespace Shotlink.Tests.Helpers;

/// <summary>
/// Creates a temporary directory for a test and deletes it (recursively) on disposal.
/// </summary>
internal sealed class TempFolder : IDisposable
{
    /// <summary>
    /// Gets the full path to the temporary directory.
    /// </summary>
    public string Path { get; }

    public TempFolder()
    {
        Path = Directory.CreateTempSubdirectory().FullName;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup; the OS temp folder will reclaim it.
        }
    }
}

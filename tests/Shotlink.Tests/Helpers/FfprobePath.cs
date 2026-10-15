namespace Shotlink.Tests.Helpers;

/// <summary>
/// Sets the <c>FFPROBE_PATH</c> environment variable for the duration of a test and
/// restores the previous value on disposal. Because <c>FFPROBE_PATH</c> is consulted
/// first by <c>FileScannerService</c> (and only used when the file exists), pointing it
/// at a fake executable makes ffprobe behavior deterministic.
/// </summary>
internal sealed class FfprobePath : IDisposable
{
    private readonly string? _previous;

    public FfprobePath(string? newPath)
    {
        _previous = Environment.GetEnvironmentVariable("FFPROBE_PATH");
        Environment.SetEnvironmentVariable("FFPROBE_PATH", newPath);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("FFPROBE_PATH", _previous);
    }
}

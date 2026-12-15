namespace Shotlink.Core.Projects;

/// <summary>Filesystem operations PathResolver uses to inspect media references.</summary>
internal interface IMediaFileSystem
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    FileAttributes GetAttributes(string path);
    IEnumerable<string> EnumerateFiles(string path, string pattern, EnumerationOptions options);
    IEnumerable<string> EnumerateDirectories(string path, string pattern, EnumerationOptions options);
    MediaFileMetadata GetMetadata(string path);
    Stream OpenRead(string path);
}

internal readonly record struct MediaFileMetadata(long Length, DateTime LastWriteTimeUtc);

internal sealed class MediaFileSystem : IMediaFileSystem
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public FileAttributes GetAttributes(string path) => File.GetAttributes(path);
    public IEnumerable<string> EnumerateFiles(string path, string pattern, EnumerationOptions options) =>
        Directory.EnumerateFiles(path, pattern, options);
    public IEnumerable<string> EnumerateDirectories(string path, string pattern, EnumerationOptions options) =>
        Directory.EnumerateDirectories(path, pattern, options);
    public MediaFileMetadata GetMetadata(string path)
    {
        var info = new FileInfo(path);
        return new MediaFileMetadata(info.Length, info.LastWriteTimeUtc);
    }
    public Stream OpenRead(string path) => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
        64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
}

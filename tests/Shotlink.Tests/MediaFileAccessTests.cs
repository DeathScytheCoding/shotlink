using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public sealed class MediaFileAccessTests
{
    [Fact]
    public async Task Consumers_DoNotInspectOrOpenUnapprovedStoredMedia()
    {
        using var folder = new TempFolder();
        using var database = new TestDatabase();
        var projectRoot = Path.GetDirectoryName(database.DatabasePath)!;
        var allowed = Directory.CreateDirectory(Path.Combine(folder.Path, "allowed")).FullName;
        var blocked = Directory.CreateDirectory(Path.Combine(folder.Path, "blocked")).FullName;
        var goodFile = Path.Combine(allowed, "good.mp4");
        var blockedFile = Path.Combine(blocked, "blocked.mp4");
        await File.WriteAllTextAsync(goodFile, "good");
        await File.WriteAllTextAsync(blockedFile, "private");

        var policy = new MediaPathAccessPolicy();
        policy.ApproveRoot(allowed, projectRoot);
        var files = new RecordingFileSystem();
        var resolver = new PathResolver(policy, files);
        var scanner = new FileScannerService(database.Options, NullLogger<FileScannerService>.Instance, resolver);
        var scanned = await scanner.ScanFilesAsync([blockedFile], CancellationToken.None, projectRoot,
            database.Options, ScanMode.Refresh);
        Assert.Empty(scanned.NewEntries);

        var browser = new MediaBrowserViewModel(resolver) { ProjectRoot = projectRoot };
        Assert.False(browser.NavigateTo(blocked));
        Assert.True(browser.NavigateTo(allowed));

        await using (var context = new ProductionContext(database.Options))
        {
            var shot = new Shot { Name = "Shot" };
            var good = new FileEntry { FileName = "good.mp4", FilePath = goodFile };
            var privateFile = new FileEntry { FileName = "blocked.mp4", FilePath = blockedFile };
            context.AddRange(shot, good, privateFile);
            context.ShotClips.AddRange(
                new ShotClip { ShotId = shot.Id, ClipId = good.Id, Order = 0 },
                new ShotClip { ShotId = shot.Id, ClipId = privateFile.Id, Order = 1 });
            await context.SaveChangesAsync();
        }

        var proposals = await new RelinkService(resolver).PreviewAsync(database.Options, projectRoot, allowed);
        Assert.Single(proposals);
        var exporter = new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, resolver);
        var result = await exporter.ExportAsync(database.Options, Path.Combine(folder.Path, "output"), "Delivery");
        Assert.Equal(1, result.CopiedCount);
        Assert.Equal(1, result.ErrorsCount);
        Assert.Contains(files.OpenedPaths, path => path == goodFile);
        Assert.DoesNotContain(files.AccessedPaths, path => IsWithin(blocked, path));
    }

    [Fact]
    public void Resolve_ChecksReparseAncestorsBeforeInspectingChildren()
    {
        using var folder = new TempFolder();
        var root = Directory.CreateDirectory(Path.Combine(folder.Path, "approved")).FullName;
        var link = Directory.CreateDirectory(Path.Combine(root, "link")).FullName;
        var child = Path.Combine(link, "clip.mp4");
        File.WriteAllText(child, "fixture");
        var policy = new MediaPathAccessPolicy();
        policy.ApproveRoot(root);
        var files = new RecordingFileSystem(link);
        var resolution = new PathResolver(policy, files).Resolve(new FileEntry { FilePath = child }, null);
        Assert.True(resolution.IsAccessBlocked);
        Assert.DoesNotContain(files.AccessedPaths, path => IsWithin(link, path) && path != link);
    }

    private static bool IsWithin(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }

    private sealed class RecordingFileSystem(string? reparsePath = null) : IMediaFileSystem
    {
        private readonly MediaFileSystem _inner = new();
        public List<string> AccessedPaths { get; } = new();
        public List<string> OpenedPaths { get; } = new();
        private string Record(string path) { AccessedPaths.Add(path); return path; }
        public bool FileExists(string path) => _inner.FileExists(Record(path));
        public bool DirectoryExists(string path) => _inner.DirectoryExists(Record(path));
        public FileAttributes GetAttributes(string path) => Record(path) == reparsePath
            ? FileAttributes.ReparsePoint : _inner.GetAttributes(path);
        public IEnumerable<string> EnumerateFiles(string path, string pattern, EnumerationOptions options) =>
            _inner.EnumerateFiles(Record(path), pattern, options);
        public IEnumerable<string> EnumerateDirectories(string path, string pattern, EnumerationOptions options) =>
            _inner.EnumerateDirectories(Record(path), pattern, options);
        public MediaFileMetadata GetMetadata(string path) => _inner.GetMetadata(Record(path));
        public Stream OpenRead(string path)
        {
            OpenedPaths.Add(path);
            return _inner.OpenRead(Record(path));
        }
    }
}

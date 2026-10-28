using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class FileScannerServiceTests
{
    private readonly string _tempDir = Directory.CreateTempSubdirectory().FullName;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public async Task ScanFolderAsync_ThrowsArgumentException_WhenPathIsNullOrWhitespace(string? folderPath)
    {
        // Arrange
        using var db = new TestDatabase();
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        // Act / Assert
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ScanFolderAsync(folderPath!));
    }

    [Fact]
    public async Task ScanFolderAsync_ThrowsDirectoryNotFoundException_WhenFolderDoesNotExist()
    {
        // Arrange
        using var db = new TestDatabase();
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        // A path that is guaranteed not to exist (no directory is created).
        var missingFolder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        // Act / Assert
        await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => service.ScanFolderAsync(missingFolder));
    }

    [Fact]
    public async Task ScanFolderAsync_FindsVideoFiles_IgnoresNonVideo()
    {
        // Arrange
        using var db = new TestDatabase();
        using var folder = new TempFolder();
        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        // Supported video files (note the mixed-case extension).
        File.WriteAllText(Path.Combine(folder.Path, "video1.mp4"), "x");
        File.WriteAllText(Path.Combine(folder.Path, "video2.MOV"), "x");

        // Non-video files that must be ignored.
        File.WriteAllText(Path.Combine(folder.Path, "notes.txt"), "x");
        File.WriteAllText(Path.Combine(folder.Path, "image.jpg"), "x");
        File.WriteAllText(Path.Combine(folder.Path, "archive.zip"), "x");

        // Act
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;

        // Assert: only the two video files are returned.
        Assert.Equal(2, entries.Count);
        var names = entries.Select(e => e.FileName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "video1.mp4", "video2.MOV" }, names);

        // Assert: exactly those two rows were persisted.
        await using var context = new ProductionContext(db.Options);
        Assert.Equal(2, await context.FileEntries.CountAsync());
    }

    [Fact]
    public async Task ScanFolderAsync_RecursivelyScansSubdirectories()
    {
        // Arrange
        using var db = new TestDatabase();
        using var folder = new TempFolder();
        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        // Video files at three different depths.
        File.WriteAllText(Path.Combine(folder.Path, "a.mp4"), "x");
        var sub = Directory.CreateDirectory(Path.Combine(folder.Path, "sub"));
        File.WriteAllText(Path.Combine(sub.FullName, "b.mp4"), "x");
        var deep = Directory.CreateDirectory(Path.Combine(sub.FullName, "deep"));
        File.WriteAllText(Path.Combine(deep.FullName, "c.mkv"), "x");

        // A non-video file in a subdirectory must still be ignored.
        File.WriteAllText(Path.Combine(sub.FullName, "notes.txt"), "x");

        // Act
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;

        // Assert: all three video files across depths are found.
        Assert.Equal(3, entries.Count);
        var names = entries.Select(e => e.FileName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "a.mp4", "b.mp4", "c.mkv" }, names);
    }

    [Fact]
    public async Task ScanFolderAsync_PreservesIdentity_WhenRescanningExistingFile()
    {
        // Arrange
        using var db = new TestDatabase();
        using var folder = new TempFolder();
        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        var videoPath = Path.Combine(folder.Path, "video.mp4");
        File.WriteAllText(videoPath, "x");

        // Act 1: initial scan. The file is new, so it is reported as a newly added entry. The
        // transient Guid on the returned object differs from the persisted identity, so read the
        // stable id from the database.
        var first = await service.ScanFolderAsync(folder.Path);
        Assert.Single(first.NewEntries);
        await using var context1 = new ProductionContext(db.Options);
        var firstId = Assert.Single(await context1.FileEntries.ToListAsync()).Id;

        // Simulate the file changing on disk (larger content).
        File.AppendAllText(videoPath, "yyyyy");
        var newSize = new FileInfo(videoPath).Length;

        // Act 2: re-scan the same folder.
        var second = await service.ScanFolderAsync(folder.Path);

        // Assert: the re-scan reports no new entries (the file was already present) but does report
        // the existing identity, so a caller can treat it as a no-op add instead of a new add.
        Assert.Empty(second.NewEntries);
        Assert.Equal(new[] { firstId }, second.AlreadyPresentIds);

        await using var context2 = new ProductionContext(db.Options);
        var persisted = Assert.Single(await context2.FileEntries.ToListAsync());
        Assert.Equal(firstId, persisted.Id);

        // Assert: the changed metadata was updated in place.
        Assert.Equal(newSize, persisted.FileSize);
    }

    [Fact]
    public async Task ScanFolderAsync_PopulatesMetadata_FromFfprobeOutput()
    {
        // Arrange
        using var db = new TestDatabase();
        using var folder = new TempFolder();

        // A fake ffprobe that reports a 12.5s, 1920x1080 h264 clip.
        const string json =
            "{\"format\":{\"duration\":\"12.5\"},\"streams\":[{\"width\":1920,\"height\":1080,\"codec_name\":\"h264\"}]}";
        using var ffprobe = new FfprobePath(FakeFfprobe.CreateJson(folder.Path, json));
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        File.WriteAllText(Path.Combine(folder.Path, "video.mp4"), "x");

        // Act
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;
        var entry = Assert.Single(entries);

        // Assert: media metadata parsed from the ffprobe JSON.
        Assert.Equal(TimeSpan.FromSeconds(12.5), entry.Duration);
        Assert.Equal(1920, entry.Width);
        Assert.Equal(1080, entry.Height);
        Assert.Equal("h264", entry.Codec);
    }

    [Fact]
    public async Task ScanFolderAsync_LeavesMetadataNull_ButSucceeds_WhenFfprobeFails()
    {
        // Arrange
        using var db = new TestDatabase();
        using var folder = new TempFolder();
        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var service = new FileScannerService(db.Options, NullLogger<FileScannerService>.Instance, new PathResolver());

        File.WriteAllText(Path.Combine(folder.Path, "video.mp4"), "x");

        // Act: the scan must not throw even though ffprobe fails for the file.
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;
        var entry = Assert.Single(entries);

        // Assert: the file is still discovered/persisted, but media metadata is null.
        Assert.Null(entry.Duration);
        Assert.Null(entry.Width);
        Assert.Null(entry.Height);
        Assert.Null(entry.Codec);

        await using var context = new ProductionContext(db.Options);
        Assert.Equal(1, await context.FileEntries.CountAsync());
    }

    [Fact]
    public async Task ScanFolderAsync_Persists_WithExactlyOneSaveChanges()
    {
        // Arrange: file-backed DB (so schema persists across contexts) with an interceptor
        // that counts SaveChanges calls.
        using var folder = new TempFolder();
        var dbPath = Path.Combine(folder.Path, "scan.db");
        var interceptor = new CountingSaveChangesInterceptor();
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={dbPath};Pooling=False");
        builder.AddInterceptors(interceptor);
        var options = builder.Options;

        // The service assumes the schema exists, so create it before the scan.
        using var seed = new ProductionContext(options);
        seed.Database.EnsureCreated();

        using var ffprobe = new FfprobePath(FakeFfprobe.CreateJson(folder.Path,
            "{\"format\":{\"duration\":\"1.0\"}}"));
        var service = new FileScannerService(options, NullLogger<FileScannerService>.Instance, new PathResolver());

        File.WriteAllText(Path.Combine(folder.Path, "one.mp4"), "x");
        File.WriteAllText(Path.Combine(folder.Path, "two.mp4"), "x");
        File.WriteAllText(Path.Combine(folder.Path, "three.mkv"), "x");

        // Act: observe the number of SaveChanges calls across the whole scan.
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;

        // Assert: three files persisted, exactly one SaveChanges call for the entire scan.
        Assert.Equal(3, entries.Count);
        Assert.Equal(1, interceptor.SaveChangesCount);
    }

    [Fact]
    public async Task ScanFolderAsync_PopulatesRelativeHint_WhenProjectRootSupplied()
    {
        // Arrange: a project directory whose media folder lives inside it.
        var projectRoot = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(projectRoot);
        var mediaDir = Path.Combine(projectRoot, "media");
        Directory.CreateDirectory(mediaDir);
        var dbPath = Path.Combine(projectRoot, "project.shotlink");

        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={dbPath};Pooling=False");
        var options = builder.Options;

        using var seed = new ProductionContext(options);
        seed.Database.EnsureCreated();

        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(mediaDir));
        var service = new FileScannerService(options, NullLogger<FileScannerService>.Instance, new PathResolver());

        File.WriteAllText(Path.Combine(mediaDir, "clip.mp4"), "x");

        // Act: scan the in-project media folder while passing the project root.
        var entries = (await service.ScanFolderAsync(mediaDir, CancellationToken.None, projectRoot)).NewEntries;

        // Assert: the persisted entry carries a relative hint that stays inside the root.
        var entry = Assert.Single(entries);
        Assert.False(string.IsNullOrWhiteSpace(entry.RelativePathHint));
        Assert.False(entry.RelativePathHint!.StartsWith("..", StringComparison.Ordinal));

        // And it resolves to the actual file relative to the project root.
        var resolved = new PathResolver().Resolve(entry, projectRoot);
        Assert.True(resolved.Exists);
    }

    [Fact]
    public async Task ScanFolderAsync_LeavesHintNull_WhenNoProjectRootSupplied()
    {
        // Arrange.
        using var folder = new TempFolder();
        var dbPath = Path.Combine(folder.Path, "project.shotlink");

        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={dbPath};Pooling=False");
        var options = builder.Options;

        using var seed = new ProductionContext(options);
        seed.Database.EnsureCreated();

        using var ffprobe = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var service = new FileScannerService(options, NullLogger<FileScannerService>.Instance, new PathResolver());

        File.WriteAllText(Path.Combine(folder.Path, "clip.mp4"), "x");

        // Act: scan without a project root.
        var entries = (await service.ScanFolderAsync(folder.Path)).NewEntries;

        // Assert: no relative hint is stamped when no project root is available.
        var entry = Assert.Single(entries);
        Assert.Null(entry.RelativePathHint);
    }
}

/// <summary>
/// Counts how many times <see cref="DbContext.SaveChanges"/> is invoked. Used to assert that a
/// scan persists all discovered entries in a single SaveChanges call.
/// </summary>
internal sealed class CountingSaveChangesInterceptor : SaveChangesInterceptor
{
    private int _count;

    public int SaveChangesCount
    {
        get => Interlocked.CompareExchange(ref _count, 0, 0);
        set => _count = value;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _count);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

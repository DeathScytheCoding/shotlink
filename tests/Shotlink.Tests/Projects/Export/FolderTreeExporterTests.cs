using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Tests.Helpers;
using System.Threading;
using Xunit;

namespace Shotlink.Tests.Projects.Export;

/// <summary>
/// Tests for the folder-tree exporter, which copies each shot's linked clips into a per-shot folder
/// tree beneath a titled destination folder.
/// </summary>
public sealed class FolderTreeExporterTests : IDisposable
{
    private readonly string _tempDir;

    public FolderTreeExporterTests()
    {
        _tempDir = Path.Combine(Environment.CurrentDirectory, ".test-temp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        try { Directory.Delete(Path.GetDirectoryName(_tempDir)!); } catch { }
    }

    private static DbContextOptions<ProductionContext> NewOptions(string path) =>
        new DbContextOptionsBuilder<ProductionContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;

    private static FolderTreeExporter NewExporter() =>
        new FolderTreeExporter(NullLogger<FolderTreeExporter>.Instance);

    /// <summary>
    /// Seeds a project with a media folder of real clip files and returns the options and the expected
    /// absolute media paths.
    /// </summary>
    private (DbContextOptions<ProductionContext> Options, List<string> AllPaths) SeedProject(string path)
    {
        var mediaDir = Path.GetFullPath(Path.Combine(_tempDir, "media"));
        Directory.CreateDirectory(mediaDir);

        var a01ClipA = Path.Combine(mediaDir, "A_01_clipA.mp4");
        var a01ClipB = Path.Combine(mediaDir, "A_01_clipB.mp4");
        var b02Clip = Path.Combine(mediaDir, "B_02_clip.mp4");
        var emptyClip = Path.Combine(mediaDir, "empty_clip.mp4");
        File.WriteAllText(a01ClipA, "not real media, just bytes");
        File.WriteAllText(a01ClipB, "not real media, just bytes");
        File.WriteAllText(b02Clip, "not real media, just bytes");
        File.WriteAllText(emptyClip, "not real media, just bytes");

        var options = NewOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var a01 = new Shot { Name = "A_01" };
        var b02 = new Shot { Name = "B_02" };
        var emptyShot = new Shot { Name = string.Empty };
        ctx.Shots.AddRange(a01, b02, emptyShot);
        ctx.SaveChanges();

        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipA.mp4", a01ClipA).Id, Order = 0 },
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipB.mp4", a01ClipB).Id, Order = 1 },
            new ShotClip { ShotId = b02.Id, ClipId = AddFileEntry(ctx, "B_02_clip.mp4", b02Clip).Id, Order = 0 },
            new ShotClip { ShotId = emptyShot.Id, ClipId = AddFileEntry(ctx, "empty_clip.mp4", emptyClip).Id, Order = 0 }
        );
        ctx.SaveChanges();

        return (options, new List<string> { a01ClipA, a01ClipB, b02Clip, emptyClip });
    }

    private static FileEntry AddFileEntry(ProductionContext ctx, string fileName, string absolutePath)
    {
        var entry = new FileEntry
        {
            Id = Guid.NewGuid(),
            FileName = fileName,
            FilePath = Path.GetFullPath(absolutePath),
            FileSize = 10,
            LastModifiedUtc = DateTime.UtcNow,
        };
        ctx.FileEntries.Add(entry);
        return entry;
    }

    [Fact]
    public async Task ExportAsync_CopiesEveryShotClips_IntoPerShotFolders()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, expectedPaths) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None);

        Assert.True(result.IsFolder);
        Assert.Equal(3, result.ExportedCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(0, result.ErrorsCount);

        var root = Path.GetFullPath(result.DestinationPath);
        Assert.True(Directory.Exists(root));
        Assert.True(Directory.Exists(Path.Combine(root, "A_01")));
        Assert.True(Directory.Exists(Path.Combine(root, "B_02")));

        // Every seeded clip was copied at the expected destination path.
        Assert.True(File.Exists(Path.Combine(root, "A_01", "A_01_clipA.mp4")));
        Assert.True(File.Exists(Path.Combine(root, "A_01", "A_01_clipB.mp4")));
        Assert.True(File.Exists(Path.Combine(root, "B_02", "B_02_clip.mp4")));
    }

    [Fact]
    public async Task ExportAsync_ShotWithEmptyName_UsesGuidSubfolder()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, expectedPaths) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var exporter = NewExporter();

        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);
        var emptyShot = shots.First(s => string.IsNullOrEmpty(s.Name));

        var result = await exporter.ExportAsync(shots, dest, CancellationToken.None);

        var expectedSubfolder = Path.Combine(Path.GetFullPath(result.DestinationPath), emptyShot.ShotId.ToString());
        Assert.True(Directory.Exists(expectedSubfolder));
        Assert.True(File.Exists(Path.Combine(expectedSubfolder, "empty_clip.mp4")));
    }

    [Fact]
    public async Task ExportAsync_SkipsAndCountsMissingClips()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, allPaths) = SeedProject(projectPath);

        File.Delete(allPaths[2]); // B_02_clip.mp4

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None);

        Assert.Equal(1, result.MissingCount);
        Assert.Equal(3, result.ExportedCount);
        Assert.False(File.Exists(Path.Combine(Path.GetFullPath(result.DestinationPath), "B_02", "B_02_clip.mp4")));
    }

    [Fact]
    public async Task ExportAsync_ThrowsOnCancellation_WhenTokenCancelled()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _) = SeedProject(projectPath);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var dest = Path.Combine(_tempDir, "out");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await NewExporter().ExportAsync(
                await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
                dest, cts.Token));
    }

    [Fact]
    public async Task ExportAsync_ReportsProgressToCompletion()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var reported = new List<int>();
        var progress = new RecordingProgress(reported);

        await NewExporter().ExportAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None, progress);

        // Progress advances across the 4 clip links (25, 50, 75, 100) and ends at 100.
        Assert.Equal(25, reported.Min());
        Assert.Equal(100, reported.Max());
        Assert.Contains(100, reported);
        Assert.Contains(25, reported);
        Assert.Contains(50, reported);
        Assert.Contains(75, reported);
        Assert.Contains(100, reported);
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        private readonly List<int> _values;

        public RecordingProgress(List<int> values) => _values = values;

        public void Report(int value) => _values.Add(value);
    }
}

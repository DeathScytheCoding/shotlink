using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Tests.Helpers;
using System.Threading;
using Xunit;

namespace Shotlink.Tests.Projects.Export;

/// <summary>
/// Tests for <see cref="ExportQuery.LoadShotsAsync"/>, which loads the shots to export as
/// <see cref="ExportableShot"/> values.
/// </summary>
public sealed class ExportQueryTests : IDisposable
{
    private readonly string _tempDir;

    public ExportQueryTests()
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

    /// <summary>
    /// Seeds a project with clips in a non-sequential link order and returns the options, the media
    /// paths, and the id of the empty-name shot.
    /// </summary>
    private (DbContextOptions<ProductionContext> Options, List<string> AllPaths, Guid EmptyShotId, Guid ShotA01Id) SeedProject(string path)
    {
        var mediaDir = Path.GetFullPath(Path.Combine(_tempDir, "media"));
        Directory.CreateDirectory(mediaDir);

        var a01ClipA = Path.Combine(mediaDir, "A_01_clipA.mp4");
        var a01ClipB = Path.Combine(mediaDir, "A_01_clipB.mp4");
        File.WriteAllText(a01ClipA, "not real media, just bytes");
        File.WriteAllText(a01ClipB, "not real media, just bytes");

        var options = NewOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var a01 = new Shot { Name = "A_01" };
        var emptyShot = new Shot { Name = string.Empty };
        ctx.Shots.AddRange(a01, emptyShot);
        ctx.SaveChanges();

        // Link order is intentionally reversed: order 1 first, then order 0.
        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipB.mp4", a01ClipB).Id, Order = 1 },
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipA.mp4", a01ClipA).Id, Order = 0 }
        );
        ctx.SaveChanges();

        return (options, new List<string> { a01ClipA, a01ClipB }, emptyShot.Id, a01.Id);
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
    public async Task LoadShotsAsync_ReturnsAllShots_WithClipsOrderedByLinkOrder()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _, shotA01Id) = SeedProject(projectPath);

        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        // Two shots were loaded.
        Assert.Equal(2, shots.Count);

        // The named shot's clips are ordered by link Order (0 before 1), not insertion order.
        var a01 = shots.First(s => s.ShotId == shotA01Id);
        Assert.Equal("A_01_clipA.mp4", a01.Clips[0].FileName);
        Assert.Equal("A_01_clipB.mp4", a01.Clips[1].FileName);
    }

    [Fact]
    public async Task LoadShotsAsync_ShotWithEmptyName_IsEmittedWithEmptyName()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, emptyShotId, _) = SeedProject(projectPath);

        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        var emptyShot = shots.First(s => s.ShotId == emptyShotId);
        // ExportQuery preserves the shot's stored name (empty here); the folder-tree exporter
        // substitutes the Guid for the subfolder name at export time, so the query keeps it empty.
        Assert.Empty(emptyShot.Name);
    }

    [Fact]
    public async Task LoadShotsAsync_EmitsShotWithNoClips_EmptyClips()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _, _) = SeedProject(projectPath);

        // Add a shot with no clips.
        using var ctx = new ProductionContext(options);
        ctx.Shots.Add(new Shot { Name = "C_03" });
        ctx.SaveChanges();

        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        var c03 = shots.First(s => s.Name == "C_03");
        Assert.Empty(c03.Clips);
    }

    [Fact]
    public async Task LoadShotsAsync_ThrowsOnCancellation_WhenTokenCancelled()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _, _) = SeedProject(projectPath);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ExportQuery.LoadShotsAsync(options, null, cts.Token));
    }
}

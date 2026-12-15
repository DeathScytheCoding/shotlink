using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for V1-06: the persisted, user-editable shot order (<see cref="Shot.Order"/>), the
/// move-up/move-down logic on the shot list, and its use by the exports.
/// </summary>
public partial class ShotListViewModelTests
{
    private static async Task SeedShotsAsync(TestDatabase db, params (string Name, int Order)[] shots)
    {
        await using var context = new ProductionContext(db.Options);
        foreach (var (name, order) in shots)
            context.Shots.Add(new Shot { Name = name, Order = order });
        await context.SaveChangesAsync();
    }

    private static async Task<List<string>> StoredNamesInOrderAsync(TestDatabase db)
    {
        await using var context = new ProductionContext(db.Options);
        return await context.Shots.OrderBy(s => s.Order).Select(s => s.Name).ToListAsync();
    }

    [Fact]
    public async Task LoadShotsAsync_UsesStoredOrder_NotCreationOrder()
    {
        var (db, vm) = Create();
        // Created A, B, C but stored order is C, A, B.
        await SeedShotsAsync(db, ("A", 1), ("B", 2), ("C", 0));

        await vm.LoadShotsAsync();

        Assert.Equal(new[] { "C", "A", "B" }, vm.Shots.Select(s => s.Name));
        Assert.Equal(new[] { "C", "A", "B" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task MoveShotAsync_Up_SwapsWithNeighbor_AndPersists()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1), ("C", 2));
        await vm.LoadShotsAsync();
        var b = vm.Shots.Single(s => s.Name == "B");

        var (success, _) = await vm.MoveShotAsync(b.ShotId, -1);

        Assert.True(success);
        Assert.Equal(new[] { "B", "A", "C" }, vm.FilteredShots.Select(s => s.Name));
        Assert.Equal(new[] { "B", "A", "C" }, vm.Shots.Select(s => s.Name));
        Assert.Equal(new[] { "B", "A", "C" }, await StoredNamesInOrderAsync(db));

        // A fresh view model loading from the same database sees the reordered list.
        var reloaded = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
        await reloaded.LoadShotsAsync();
        Assert.Equal(new[] { "B", "A", "C" }, reloaded.Shots.Select(s => s.Name));
    }

    [Fact]
    public async Task MoveShotAsync_Down_SwapsWithNeighbor_AndPersists()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1), ("C", 2));
        await vm.LoadShotsAsync();
        var a = vm.Shots.Single(s => s.Name == "A");

        var (success, _) = await vm.MoveShotAsync(a.ShotId, 1);

        Assert.True(success);
        Assert.Equal(new[] { "B", "A", "C" }, await StoredNamesInOrderAsync(db));
    }

    [Fact]
    public async Task MoveShotAsync_TopUp_IsRejected_AndChangesNothing()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1));
        await vm.LoadShotsAsync();

        var (success, _) = await vm.MoveShotAsync(vm.Shots.First().ShotId, -1);

        Assert.False(success);
        Assert.Equal(new[] { "A", "B" }, await StoredNamesInOrderAsync(db));
        Assert.Equal(new[] { "A", "B" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task MoveShotAsync_BottomDown_IsRejected_AndChangesNothing()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1));
        await vm.LoadShotsAsync();

        var (success, _) = await vm.MoveShotAsync(vm.Shots.Last().ShotId, 1);

        Assert.False(success);
        Assert.Equal(new[] { "A", "B" }, await StoredNamesInOrderAsync(db));
    }

    [Fact]
    public async Task CanMoveUpAndDown_AreFalseOnlyAtTheEnds()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1), ("C", 2));
        await vm.LoadShotsAsync();

        Assert.False(vm.FilteredShots[0].CanMoveUp);
        Assert.True(vm.FilteredShots[0].CanMoveDown);
        Assert.True(vm.FilteredShots[1].CanMoveUp);
        Assert.True(vm.FilteredShots[1].CanMoveDown);
        Assert.True(vm.FilteredShots[2].CanMoveUp);
        Assert.False(vm.FilteredShots[2].CanMoveDown);

        // Moving the last shot to the top updates the end flags.
        await vm.MoveShotAsync(vm.FilteredShots[2].ShotId, -1);
        await vm.MoveShotAsync(vm.FilteredShots[1].ShotId, -1);

        Assert.Equal("C", vm.FilteredShots[0].Name);
        Assert.False(vm.FilteredShots[0].CanMoveUp);
        Assert.False(vm.FilteredShots[2].CanMoveDown);
    }

    [Fact]
    public async Task MoveShotAsync_KeepsSelection()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 1), ("C", 2));
        await vm.LoadShotsAsync();
        var b = vm.Shots.Single(s => s.Name == "B");
        vm.SelectedShot = b;

        await vm.MoveShotAsync(b.ShotId, -1);

        Assert.Same(b, vm.SelectedShot);
    }

    [Fact]
    public async Task MoveShotAsync_WithFilter_MovesAcrossHiddenShots_AndKeepsFilter()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("Alpha", 0), ("Zed", 1), ("Alpine", 2));
        await vm.LoadShotsAsync();
        vm.SearchQuery = "al"; // matches Alpha and Alpine; Zed is hidden.

        var alpine = vm.FilteredShots.Single(s => s.Name == "Alpine");
        var (success, _) = await vm.MoveShotAsync(alpine.ShotId, -1);

        Assert.True(success);
        Assert.Equal(new[] { "Alpine", "Alpha" }, vm.FilteredShots.Select(s => s.Name));
        Assert.Equal(new[] { "Alpine", "Alpha", "Zed" }, await StoredNamesInOrderAsync(db));
    }

    [Fact]
    public async Task CreateShotAsync_AppendsToEndOfStoredOrder()
    {
        var (db, vm) = Create();
        await SeedShotsAsync(db, ("A", 0), ("B", 5));
        await vm.LoadShotsAsync();

        await vm.CreateShotAsync("C", null, null);

        Assert.Equal(new[] { "A", "B", "C" }, await StoredNamesInOrderAsync(db));
    }
}

/// <summary>
/// Export-side checks for V1-06: both exports must emit shots in the stored <see cref="Shot.Order"/>.
/// </summary>
public sealed class ShotOrderExportTests : IDisposable
{
    private readonly string _tempDir;

    public ShotOrderExportTests()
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

    [Fact]
    public async Task Migration005_SeedsOrderFromCreatedAt_ForExistingShots()
    {
        var options = NewOptions(Path.Combine(_tempDir, "upgrade.shotlink"));
        await using var ctx = new ProductionContext(options);

        // Build the pre-V1-06 schema, insert shots out of creation order, then upgrade.
        var migrator = ctx.GetService<IMigrator>();
        await migrator.MigrateAsync("20261023040226_004_ShotlinkProjectManifest_MediaFolderHint");

        string Insert(string name, string createdAt) =>
            $"INSERT INTO \"Shots\" (\"Id\", \"Name\", \"Status\", \"CreatedAt\") VALUES ('{Guid.NewGuid()}', '{name}', 0, '{createdAt}')";
        await ctx.Database.ExecuteSqlRawAsync(Insert("Third", "2026-03-01 00:00:00"));
        await ctx.Database.ExecuteSqlRawAsync(Insert("First", "2026-01-01 00:00:00"));
        await ctx.Database.ExecuteSqlRawAsync(Insert("Second", "2026-02-01 00:00:00"));

        await migrator.MigrateAsync();

        var ordered = await ctx.Shots.OrderBy(s => s.Order).Select(s => new { s.Name, s.Order }).ToListAsync();
        Assert.Equal(new[] { "First", "Second", "Third" }, ordered.Select(s => s.Name));
        Assert.Equal(new[] { 0, 1, 2 }, ordered.Select(s => s.Order));
    }

    [Fact]
    public async Task ExportQuery_UsesStoredOrder()
    {
        var options = NewOptions(Path.Combine(_tempDir, "project.shotlink"));
        await using (var ctx = new ProductionContext(options))
        {
            await ctx.Database.MigrateAsync();
            // Created A, B, C; stored order is C, A, B.
            ctx.Shots.AddRange(
                new Shot { Name = "A", Order = 1 },
                new Shot { Name = "B", Order = 2 },
                new Shot { Name = "C", Order = 0 });
            await ctx.SaveChangesAsync();
        }

        var shots = await ExportQuery.LoadShotsAsync(options, null);

        Assert.Equal(new[] { "C", "A", "B" }, shots.Select(s => s.Name));
        Assert.Equal(new[] { 0, 1, 2 }, shots.Select(s => s.Order));
    }

    [Fact]
    public async Task ClipFolderExporter_UsesStoredOrder()
    {
        // Two shots share a folder name; the one earlier in stored order must claim the base
        // filename (the other gets a collision-safe name).
        var mediaA = Path.Combine(_tempDir, "mediaA");
        var mediaB = Path.Combine(_tempDir, "mediaB");
        Directory.CreateDirectory(mediaA);
        Directory.CreateDirectory(mediaB);
        var clipA = Path.Combine(mediaA, "clip.mp4");
        var clipB = Path.Combine(mediaB, "clip.mp4");
        File.WriteAllText(clipA, "from-first-in-order");
        File.WriteAllText(clipB, "from-second-in-order");
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir, _tempDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir);

        var options = NewOptions(Path.Combine(_tempDir, "project.shotlink"));
        await using (var ctx = new ProductionContext(options))
        {
            await ctx.Database.MigrateAsync();

            var later = new Shot { Name = "X", Order = 1 };   // created first, but ordered second
            var earlier = new Shot { Name = "X", Order = 0 }; // created second, but ordered first
            ctx.Shots.AddRange(later, earlier);

            var entryA = new FileEntry { Id = Guid.NewGuid(), FileName = "clip.mp4", FilePath = Path.GetFullPath(clipA), FileSize = 1, LastModifiedUtc = DateTime.UtcNow };
            var entryB = new FileEntry { Id = Guid.NewGuid(), FileName = "clip.mp4", FilePath = Path.GetFullPath(clipB), FileSize = 1, LastModifiedUtc = DateTime.UtcNow };
            ctx.FileEntries.AddRange(entryA, entryB);
            ctx.ShotClips.AddRange(
                new ShotClip { ShotId = earlier.Id, ClipId = entryA.Id, Order = 0 },
                new ShotClip { ShotId = later.Id, ClipId = entryB.Id, Order = 0 });
            await ctx.SaveChangesAsync();
        }

        var dest = Path.Combine(_tempDir, "out");
        var exporter = new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, new PathResolver());
        var result = await exporter.ExportAsync(options, dest, "Export");

        Assert.Equal(2, result.CopiedCount);
        Assert.Equal("from-first-in-order", File.ReadAllText(Path.Combine(dest, "Export", "X", "clip.mp4")));
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class ShotListViewModelTests
{
    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenShotNotFound()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        var missingShotId = Guid.NewGuid();
        var clipId = Guid.NewGuid();

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(missingShotId, clipId);

        // Assert
        Assert.False(success);
        Assert.Equal("Shot not found.", message);

        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenFileEntryNotFound()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        var missingClipId = Guid.NewGuid();

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(shotId, missingClipId);

        // Assert
        Assert.False(success);
        Assert.Equal("File entry not found.", message);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(0, await verify.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenAlreadyLinked()
    {
        // Arrange: seed a shot, a clip, and an existing link between them.
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Act: attempt to link the same pair again.
        var (success, message) = await vm.LinkClipToShotAsync(shotId, clipId);

        // Assert: rejected, and no duplicate row was created.
        Assert.False(success);
        Assert.Equal("This clip is already linked to the shot.", message);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(1, await verify.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_CreatesShotClip_WithOrderZero_ForFirstClip()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(shotId, clipId);

        // Assert: success with a user-facing message.
        Assert.True(success);
        Assert.Equal("Linked 'clip.mp4' to 'Test Shot'.", message);

        // Assert: a ShotClip was created with Order 0 and the correct endpoints.
        await using var verify = new ProductionContext(db.Options);
        var link = Assert.Single(await verify.ShotClips.ToListAsync());
        Assert.Equal(shotId, link.ShotId);
        Assert.Equal(clipId, link.ClipId);
        Assert.Equal(0, link.Order);
    }

    [Fact]
    public async Task LinkClipToShotAsync_AssignsSequentialOrder_ForMultipleClips()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId;
        var clipIds = new List<Guid>();
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            for (int i = 0; i < 3; i++)
            {
                var clip = new FileEntry { FileName = $"clip{i}.mp4", FilePath = $"/tmp/clip{i}.mp4" };
                context.FileEntries.Add(clip);
                clipIds.Add(clip.Id);
            }
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        // Act: link all three clips in order.
        for (var i = 0; i < 3; i++)
        {
            var (success, _) = await vm.LinkClipToShotAsync(shotId, clipIds[i]);
            Assert.True(success);
        }

        // Assert: orders are 0, 1, 2 in the order they were linked.
        await using var verify = new ProductionContext(db.Options);
        var links = await verify.ShotClips
            .Where(sc => sc.ShotId == shotId)
            .ToListAsync();

        var orders = clipIds
            .Select(id => links.Single(sc => sc.ClipId == id).Order)
            .ToList();
        Assert.Equal(new[] { 0, 1, 2 }, orders);
    }

    [Fact]
    public async Task LinkClipToShotAsync_UpdatesShotViewModel_OnSuccess()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Load the shot so a ShotItemViewModel exists in the bound collection.
        await vm.LoadShotsAsync();
        var shotVm = Assert.Single(vm.Shots);
        Assert.Equal(0, shotVm.ClipCount);

        // Act
        var (success, _) = await vm.LinkClipToShotAsync(shotId, clipId);
        Assert.True(success);

        // Assert: the in-memory view model reflects the new clip.
        Assert.Equal(1, shotVm.ClipCount);
        Assert.Equal("Linked: clip.mp4", shotVm.LastLinkMessage);
    }

    [Fact]
    public async Task LoadShotsAsync_PopulatesShotsCollection_WithClipCounts()
    {
        // Arrange: one shot with no clips, one shot with a single clip.
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid emptyShotId, linkedShotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var empty = new Shot { Name = "Empty Shot" };
            var linked = new Shot { Name = "Linked Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(empty);
            context.Shots.Add(linked);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = linked.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            emptyShotId = empty.Id;
            linkedShotId = linked.Id;
        }

        // Act
        await vm.LoadShotsAsync();

        // Assert: both shots are present with correct data.
        Assert.Equal(2, vm.Shots.Count);
        Assert.True(vm.HasShots);
        Assert.Equal("Loaded 2 shot(s).", vm.StatusMessage);

        var emptyVm = vm.Shots.Single(s => s.ShotId == emptyShotId);
        Assert.Equal("Empty Shot", emptyVm.Name);
        Assert.Equal(0, emptyVm.ClipCount);

        var linkedVm = vm.Shots.Single(s => s.ShotId == linkedShotId);
        Assert.Equal("Linked Shot", linkedVm.Name);
        Assert.Equal(1, linkedVm.ClipCount);
    }

    [Fact]
    public async Task LoadShotsAsync_SetsEmptyState_WhenNoShotsExist()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        // Act
        await vm.LoadShotsAsync();

        // Assert: empty-state indicators are set.
        Assert.Empty(vm.Shots);
        Assert.False(vm.HasShots);
        Assert.Equal("No shots yet.", vm.StatusMessage);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task RefreshShotAsync_UpdatesClipCount_FromDatabase()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        await vm.LoadShotsAsync();
        var shotVm = Assert.Single(vm.Shots);
        Assert.Equal(0, shotVm.ClipCount);

        // Simulate an external change: add two clips directly to the database.
        await using (var context = new ProductionContext(db.Options))
        {
            var c1 = new FileEntry { FileName = "c1.mp4", FilePath = "/tmp/c1.mp4" };
            var c2 = new FileEntry { FileName = "c2.mp4", FilePath = "/tmp/c2.mp4" };
            context.FileEntries.AddRange(c1, c2);
            await context.SaveChangesAsync();
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = c1.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = c2.Id, Order = 1 });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.RefreshShotAsync(shotId);

        // Assert: the view model now reflects the two clips.
        Assert.Equal(2, shotVm.ClipCount);
    }

    [Fact]
    public async Task CreateShotAsync_CreatesNewShotAndUpdatesViewModel()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        // Act
        var (success, message) = await vm.CreateShotAsync("Test Shot", "Some notes");

        // Assert: success and database row created
        Assert.True(success);
        Assert.Equal("Shot created successfully.", message);

        await using var context = new ProductionContext(db.Options);
        var shot = await context.Shots.FirstOrDefaultAsync(s => s.Name == "Test Shot");
        Assert.NotNull(shot);
        Assert.Equal("Some notes", shot.Notes);
        Assert.Equal(ShotStatus.Missing, shot.Status);

        // Assert: view model updated in memory
        Assert.Single(vm.Shots);
        Assert.True(vm.HasShots);
    }

    [Fact]
    public async Task CreateShotAsync_StoresNullNotesWhenBlank()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);

        // Act
        var (success, _) = await vm.CreateShotAsync("Test Shot", null);

        // Assert
        Assert.True(success);

        await using var context = new ProductionContext(db.Options);
        var shot = await context.Shots.FirstOrDefaultAsync(s => s.Name == "Test Shot");
        Assert.NotNull(shot);
        Assert.Null(shot.Notes);
    }

    // [Fact]
    // public async Task LoadShotsAsync_TransitionsMissingToLinked_OnFirstLink()
    // {
    //     // Arrange: seed a shot and a clip, then load shots.
    //     using var db = new TestDatabase();
    //     var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
    //
    //     Guid shotId, clipId;
    //     await using (var context = new ProductionContext(db.Options))
    //     {
    //         var shot = new Shot { Name = "Test Shot" };
    //         var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
    //         context.Shots.Add(shot);
    //         context.FileEntries.Add(clip);
    //
    //         // Seed a link directly in the DB so LoadShotsAsync sees it.
    //         context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
    //         await context.SaveChangesAsync();
    //
    //         shotId = shot.Id;
    //         clipId = clip.Id;
    //     }
    //
    //     // Load so the VM has a ShotItemViewModel for this shot.
    //     await vm.LoadShotsAsync();
    //     var shotVm = Assert.Single(vm.Shots);
    //     Assert.Equal(1, shotVm.ClipCount);
    //
    //     // Act: link via the VM (this is the first link).
    //     var (success, _) = await vm.LinkClipToShotAsync(shotId, clipId);
    //     Assert.True(success);
    //
    //     // Assert: DB status flipped to Linked.
    //     await using var verify = new ProductionContext(db.Options);
    //     var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
    //     Assert.Equal(ShotStatus.Linked, dbShot.Status);
    //
    //     // Assert: VM reflects the transition (ShowStatus false).
    //     Assert.False(shotVm.ShowStatus);
    // }
    //
    // [Fact]
    // public async Task LoadShotsAsync_SelfHealsStaleMissingRow_WhenClipsExistInDb()
    // {
    //     // Arrange: seed a shot with Status = Missing and a linked ShotClip directly in the DB.
    //     using var db = new TestDatabase();
    //     var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
    //
    //     Guid shotId;
    //     await using (var context = new ProductionContext(db.Options))
    //     {
    //         var shot = new Shot { Name = "Stale Shot", Status = ShotStatus.Missing };
    //         var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
    //         context.Shots.Add(shot);
    //         context.FileEntries.Add(clip);
    //
    //         // Seed a link directly in the DB, bypassing the VM.
    //         context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
    //         await context.SaveChangesAsync();
    //
    //         shotId = shot.Id;
    //     }
    //
    //     // Act: call LoadShotsAsync — should self-heal the stale row.
    //     await vm.LoadShotsAsync();
    //
    //     // Assert: DB row was flipped to Linked.
    //     await using var verify = new ProductionContext(db.Options);
    //     var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
    //     Assert.Equal(ShotStatus.Linked, dbShot.Status);
    //
    //     // Assert: VM reflects the healed state (ShowStatus false).
    //     var shotVm = vm.Shots.Single(s => s.ShotId == shotId);
    //     Assert.False(shotVm.ShowStatus);
    // }
    //
    // [Fact]
    // public async Task LoadShotsAsync_LeavesMissingAsIs_WhenNoClipsExist()
    // {
    //     // Arrange: seed a shot with Status = Missing and no clips.
    //     using var db = new TestDatabase();
    //     var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
    //
    //     Guid shotId;
    //     await using (var context = new ProductionContext(db.Options))
    //     {
    //         var shot = new Shot { Name = "Missing Shot", Status = ShotStatus.Missing };
    //         context.Shots.Add(shot);
    //         await context.SaveChangesAsync();
    //         shotId = shot.Id;
    //     }
    //
    //     // Act: load shots.
    //     await vm.LoadShotsAsync();
    //
    //     // Assert: DB row stays Missing (no clips to trigger healing).
    //     await using var verify = new ProductionContext(db.Options);
    //     var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
    //     Assert.Equal(ShotStatus.Missing, dbShot.Status);
    //
    //     // Assert: VM shows the missing status.
    //     var shotVm = vm.Shots.Single(s => s.ShotId == shotId);
    //     Assert.True(shotVm.ShowStatus);
    // }
}

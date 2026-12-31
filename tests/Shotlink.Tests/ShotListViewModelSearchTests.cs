using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for the in-memory shot-list search added by V1-01. Search filters the loaded
/// <see cref="ShotListViewModel.Shots"/> collection case-insensitively over Name or Notes
/// without touching the database or the stored (CreatedAt) order.
/// </summary>
public partial class ShotListViewModelTests
{
    [Fact]
    public async Task SearchShots_MatchesName_CaseInsensitive_ReturnsSingleShot()
    {
        // Arrange: two shots whose names differ in case from the query.
        var (db, vm) = ShotListViewModelTests.Create();

        Guid aerialId, interiorId;
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Aerial Intro" });
            context.Shots.Add(new Shot { Name = "Interior Dialogue" });
            await context.SaveChangesAsync();
            aerialId = context.Shots.Single(s => s.Name == "Aerial Intro").Id;
            interiorId = context.Shots.Single(s => s.Name == "Interior Dialogue").Id;
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "aerial";

        // Assert
        Assert.Single(vm.FilteredShots);
        Assert.Equal(aerialId, vm.FilteredShots.Single().ShotId);
        Assert.Equal(interiorId, vm.Shots.Single(s => s.Name == "Interior Dialogue").ShotId);
    }

    [Fact]
    public async Task SearchShots_MatchesNotes_ReturnsShot()
    {
        // Arrange: a shot whose Notes match but whose Name does not.
        var (db, vm) = ShotListViewModelTests.Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Pickup", Notes = "Contains the aerial drone sequence" });
            await context.SaveChangesAsync();
            shotId = context.Shots.Single().Id;
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "drone";

        // Assert
        Assert.Single(vm.FilteredShots);
        Assert.Equal(shotId, vm.FilteredShots.Single().ShotId);
    }

    [Fact]
    public async Task SearchShots_MatchesEitherNameOrNotes_ReturnsShot()
    {
        // Arrange: two shots, one matched by name, one matched only by notes.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Establishing Shot", Notes = "irrelevant" });
            context.Shots.Add(new Shot { Name = "Pickup", Notes = "night scene" });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "scene";

        // Assert: only the notes-matched shot survives.
        Assert.Single(vm.FilteredShots);
        Assert.Equal("Pickup", vm.FilteredShots.Single().Name);
    }

    [Fact]
    public async Task SearchShots_ClearingQuery_RestoresFullListAndOrder()
    {
        // Arrange: three shots.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Alpha" });
            context.Shots.Add(new Shot { Name = "Beta" });
            context.Shots.Add(new Shot { Name = "Gamma" });
            await context.SaveChangesAsync();
        }

        // Act: filter, then clear.
        await vm.LoadShotsAsync();
        vm.SearchQuery = "beta";
        vm.SearchQuery = string.Empty;

        // Assert
        Assert.Equal(3, vm.FilteredShots.Count);
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task SearchShots_PreservesStoredOrder_DespiteQueryOrder()
    {
        // Arrange: shots inserted out of alphabetical order.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Gamma" });
            context.Shots.Add(new Shot { Name = "Alpha" });
            context.Shots.Add(new Shot { Name = "Delta" });
            context.Shots.Add(new Shot { Name = "Beta" });
            await context.SaveChangesAsync();
        }

        // Act: query that matches multiple shots.
        await vm.LoadShotsAsync();
        vm.SearchQuery = "a";

        // Assert: order follows stored (CreatedAt) order, not query match order.
        Assert.Equal(new[] { "Gamma", "Alpha", "Delta", "Beta" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task SearchShots_NoMatches_SetsHasShotsAndNoMatches_KeepsHasShots()
    {
        // Arrange: one shot exists.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Alpha" });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "zzzz";

        // Assert
        Assert.Empty(vm.FilteredShots);
        Assert.True(vm.HasShotsAndNoMatches);
        Assert.True(vm.HasShots);
        Assert.False(vm.HasFilteredShots);
    }

    [Fact]
    public async Task SearchShots_EmptyList_ReturnsFalse_HasShotsAndNoMatches()
    {
        // Arrange: no shots loaded.
        var (db, vm) = ShotListViewModelTests.Create();

        await vm.LoadShotsAsync();

        // Act
        vm.SearchQuery = "anything";

        // Assert
        Assert.False(vm.HasShotsAndNoMatches);
        Assert.False(vm.HasShots);
        Assert.Empty(vm.FilteredShots);
    }
    [Fact]
    public async Task StatusFilter_MatchesSingleStatus_ReturnsOnlyThatShot()
    {
        // Arrange: three shots, one of each status.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            var noClips = new Shot { Name = "NoClips" }; // Missing (0 clips)
            var min3 = new Shot { Name = "Min3", MinimumClipsWanted = 3 }; // Incomplete (2 clips, min 3)
            var done = new Shot { Name = "Done" }; // Complete (1 clip, min 0)
            context.Shots.Add(noClips);
            context.Shots.Add(min3);
            context.Shots.Add(done);

            var a = new FileEntry { FileName = "a.mp4", FilePath = "/tmp/a.mp4" };
            var b = new FileEntry { FileName = "b.mp4", FilePath = "/tmp/b.mp4" };
            var c = new FileEntry { FileName = "c.mp4", FilePath = "/tmp/c.mp4" };
            context.FileEntries.Add(a);
            context.FileEntries.Add(b);
            context.FileEntries.Add(c);

            context.ShotClips.Add(new ShotClip { ShotId = min3.Id, ClipId = a.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = done.Id, ClipId = b.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = min3.Id, ClipId = c.Id, Order = 1 });
            await context.SaveChangesAsync();
        }

        // Act: filter to Missing only.
        await vm.LoadShotsAsync();
        vm.ShowMissing = true;

        // Assert
        Assert.Single(vm.FilteredShots);
        Assert.Equal("NoClips", vm.FilteredShots.Single().Name);
    }

    [Fact]
    public async Task StatusFilter_MultiSelect_UnionOfSelectedStatuses()
    {
        // Arrange: three shots, one of each status.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            var noClips = new Shot { Name = "NoClips" };
            var min3 = new Shot { Name = "Min3", MinimumClipsWanted = 3 }; // Incomplete (1 clip, min 3)
            var done = new Shot { Name = "Done" }; // Complete (1 clip, min 0)
            context.Shots.Add(noClips);
            context.Shots.Add(min3);
            context.Shots.Add(done);

            var a = new FileEntry { FileName = "a.mp4", FilePath = "/tmp/a.mp4" };
            var b = new FileEntry { FileName = "b.mp4", FilePath = "/tmp/b.mp4" };
            context.FileEntries.Add(a);
            context.FileEntries.Add(b);

            context.ShotClips.Add(new ShotClip { ShotId = min3.Id, ClipId = a.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = done.Id, ClipId = b.Id, Order = 0 });
            await context.SaveChangesAsync();
        }

        // Act: filter to Missing + Incomplete.
        await vm.LoadShotsAsync();
        vm.ShowMissing = true;
        vm.ShowIncomplete = true;

        // Assert: exactly the two selected, Complete excluded.
        Assert.Equal(2, vm.FilteredShots.Count);
        Assert.Equal(new[] { "NoClips", "Min3" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task StatusFilter_AndsWithSearch_KeepsOnlyMatchingStatusAndName()
    {
        // Arrange: a Missing "Alpha" and a Complete "Beta".
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            var alpha = new Shot { Name = "Alpha" }; // Missing
            var beta = new Shot { Name = "Beta" }; // Complete (1 clip, min 0)
            context.Shots.Add(alpha);
            context.Shots.Add(beta);

            var x = new FileEntry { FileName = "x.mp4", FilePath = "/tmp/x.mp4" };
            context.FileEntries.Add(x);

            context.ShotClips.Add(new ShotClip { ShotId = beta.Id, ClipId = x.Id, Order = 0 });
            await context.SaveChangesAsync();
        }

        // Act: search "beta" AND status filter Complete.
        await vm.LoadShotsAsync();
        vm.SearchQuery = "beta";
        vm.ShowComplete = true;

        // Assert: only Beta matches both.
        Assert.Single(vm.FilteredShots);
        Assert.Equal("Beta", vm.FilteredShots.Single().Name);

        // Act: switch status to Missing — "beta" no longer matches a Missing shot.
        vm.ShowComplete = false;
        vm.ShowMissing = true;

        // Assert: AND rejects it; nothing matches.
        Assert.Empty(vm.FilteredShots);
    }

    [Fact]
    public async Task StatusFilter_EmptySelection_ShowsAllShotsInOrder()
    {
        // Arrange: three shots.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Alpha" });
            context.Shots.Add(new Shot { Name = "Beta" });
            context.Shots.Add(new Shot { Name = "Gamma" });
            await context.SaveChangesAsync();
        }

        // Act: no status selected.
        await vm.LoadShotsAsync();

        // Assert: all three, stored order.
        Assert.Equal(3, vm.FilteredShots.Count);
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task StatusFilter_PerFilterCounts_MatchShotStatuses()
    {
        // Arrange: two Missing, one Incomplete, one Complete.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            var a = new Shot { Name = "A" }; // Missing
            var b = new Shot { Name = "B" }; // Missing
            var c = new Shot { Name = "C", MinimumClipsWanted = 3 }; // Incomplete (2 of 3)
            var d = new Shot { Name = "D" }; // Complete (1 clip, min 0)
            context.Shots.Add(a);
            context.Shots.Add(b);
            context.Shots.Add(c);
            context.Shots.Add(d);

            var f_a = new FileEntry { FileName = "a.mp4", FilePath = "/tmp/a.mp4" };
            var f_b = new FileEntry { FileName = "b.mp4", FilePath = "/tmp/b.mp4" };
            var f_c = new FileEntry { FileName = "c.mp4", FilePath = "/tmp/c.mp4" };
            context.FileEntries.Add(f_a);
            context.FileEntries.Add(f_b);
            context.FileEntries.Add(f_c);

            context.ShotClips.Add(new ShotClip { ShotId = c.Id, ClipId = f_a.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = d.Id, ClipId = f_b.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = c.Id, ClipId = f_c.Id, Order = 1 });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.LoadShotsAsync();

        // Assert
        Assert.Equal(2, vm.MissingShotCount);
        Assert.Equal(1, vm.IncompleteShotCount);
        Assert.Equal(1, vm.CompleteShotCount);
    }

    [Fact]
    public async Task StatusFilter_TogglingClear_ReAppliesToFullList()
    {
        // Arrange: two Missing, one Complete.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            var a = new Shot { Name = "A", Order = 0 }; // Missing
            var b = new Shot { Name = "B", Order = 1 }; // Missing
            var c = new Shot { Name = "C", Order = 2 }; // Complete (1 clip, min 0)
            context.Shots.Add(a);
            context.Shots.Add(b);
            context.Shots.Add(c);

            var f_c = new FileEntry { FileName = "c.mp4", FilePath = "/tmp/c.mp4" };
            context.FileEntries.Add(f_c);

            context.ShotClips.Add(new ShotClip { ShotId = c.Id, ClipId = f_c.Id, Order = 0 });
            await context.SaveChangesAsync();
        }

        // Act: activate Complete, then clear the filter.
        await vm.LoadShotsAsync();
        vm.ShowComplete = true;
        Assert.Equal(new[] { "C" }, vm.FilteredShots.Select(s => s.Name));

        vm.ShowComplete = false;

        // Assert: clearing restores all three.
        Assert.Equal(3, vm.FilteredShots.Count);
        Assert.Equal(new[] { "A", "B", "C" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task StatusFilter_LinkRefresh_MovesShotOutOfActiveFilter()
    {
        // Arrange: one Missing shot; activate the Missing filter.
        var (db, vm) = ShotListViewModelTests.Create();

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Pending" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
            shotId = shot.Id;
            clipId = clip.Id;
        }

        await vm.LoadShotsAsync();
        vm.ShowMissing = true;
        Assert.Single(vm.FilteredShots);

        // Act: link a clip, moving the shot from Missing to Complete.
        await vm.LinkClipToShotAsync(shotId, clipId);

        // Assert: the Missing filter now excludes the shot, and the complete count reflects it.
        Assert.Empty(vm.FilteredShots);
        Assert.Equal(1, vm.CompleteShotCount);
        Assert.Equal(0, vm.MissingShotCount);
    }
}

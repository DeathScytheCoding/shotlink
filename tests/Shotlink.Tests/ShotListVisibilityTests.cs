using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>V1-27: shots must be visible in FilteredShots after create/import/delete without touching a filter.</summary>
public partial class ShotListViewModelTests
{
    [Fact]
    public async Task CreateShot_OnEmptyList_AppearsInFilteredShots()
    {
        var (_, vm) = Create();
        await vm.LoadShotsAsync();
        await vm.CreateShotAsync("A", null, null);
        Assert.Single(vm.FilteredShots);
        Assert.False(vm.HasShotsAndNoMatches);
    }

    [Fact]
    public async Task CreateShot_OnPopulatedList_AppendsAtEnd()
    {
        var (_, vm) = Create();
        await vm.CreateShotAsync("A", null, null);
        await vm.CreateShotAsync("B", null, null);
        Assert.Equal(new[] { "A", "B" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task CreateShot_WithStatusFilterActive_ShownOnlyIfMatches()
    {
        var (_, vm) = Create();
        vm.ShowComplete = true;
        await vm.CreateShotAsync("A", null, null); // Missing -> hidden
        Assert.Empty(vm.FilteredShots);
        vm.ShowMissing = true;
        Assert.Single(vm.FilteredShots);
    }

    [Fact]
    public async Task ImportCsv_ShotsAppearWithoutTouchingFilter()
    {
        var (_, vm) = Create();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "name,notes,minimum\nOne,,\nTwo,,\n");
            var (ok, msg) = await vm.ImportShotsFromCsvAsync(path);
            Assert.True(ok, msg);
            Assert.Equal(2, vm.FilteredShots.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task DeleteShot_RemovesFromFilteredShots()
    {
        var (_, vm) = Create();
        await vm.CreateShotAsync("A", null, null);
        await vm.CreateShotAsync("B", null, null);
        await vm.DeleteShotAsync(vm.Shots[0].ShotId);
        Assert.Single(vm.FilteredShots);
        Assert.Equal("B", vm.FilteredShots[0].Name);
    }
}

public partial class ShotListViewModelTests
{
    [Fact]
    public async Task Search_MatchesLinkedClipFileName_AndReportsMatchedClip()
    {
        var (db, vm) = Create();
        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Intro" };
            var other = new Shot { Name = "Outro" };
            var clip = new FileEntry { FileName = "drone_sunrise.mp4", FilePath = "x" };
            context.AddRange(shot, other, clip);
            await context.SaveChangesAsync();
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id });
            await context.SaveChangesAsync();
            shotId = shot.Id; clipId = clip.Id;
        }

        await vm.LoadShotsAsync();
        vm.SearchQuery = "SUNRISE";

        var match = Assert.Single(vm.FilteredShots);
        Assert.Equal(shotId, match.ShotId);
        Assert.Equal("drone_sunrise.mp4", match.MatchedClipNames);

        vm.SearchQuery = "";
        Assert.Null(vm.Shots.First(s => s.ShotId == shotId).MatchedClipNames);
    }
}

public partial class ShotListViewModelTests
{
    private static async Task<(Guid okShot, Guid badShot, Guid badClip, Guid okClip)> SeedMissingAsync(TestDatabase db, string existingPath)
    {
        await using var context = new ProductionContext(db.Options);
        var okShot = new Shot { Name = "Ok" };
        var badShot = new Shot { Name = "Bad" };
        var okClip = new FileEntry { FileName = "ok.mp4", FilePath = existingPath };
        var badClip = new FileEntry { FileName = "gone.mp4", FilePath = Path.Combine(Path.GetDirectoryName(existingPath)!, "definitely-not-here-" + Guid.NewGuid() + ".mp4") };
        context.AddRange(okShot, badShot, okClip, badClip);
        await context.SaveChangesAsync();
        context.ShotClips.Add(new ShotClip { ShotId = okShot.Id, ClipId = okClip.Id });
        context.ShotClips.Add(new ShotClip { ShotId = badShot.Id, ClipId = badClip.Id });
        await context.SaveChangesAsync();
        return (okShot.Id, badShot.Id, badClip.Id, okClip.Id);
    }

    [Fact]
    public async Task MissingMediaFilter_ShowsOnlyShotsWithMissingClips()
    {
        var mediaRoot = Directory.CreateTempSubdirectory("shotlink-media-");
        var disk = Path.Combine(mediaRoot.FullName, "existing.mp4");
        File.WriteAllText(disk, "media");
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaRoot.FullName);
        try
        {
            var (db, vm) = Create();
            var (okShot, badShot, _, _) = await SeedMissingAsync(db, disk);
            await vm.LoadShotsAsync();

            Assert.Equal(2, vm.FilteredShots.Count);
            vm.ShowMissingMedia = true;
            var only = Assert.Single(vm.FilteredShots);
            Assert.Equal(badShot, only.ShotId);
            Assert.True(only.HasMissingMedia);
            Assert.True(only.LinkedClips[0].IsMissing);
            vm.ShowMissingMedia = false;
            Assert.Equal(2, vm.FilteredShots.Count);
        }
        finally { mediaRoot.Delete(recursive: true); }
    }

    [Fact]
    public async Task OpenClipFolder_RevealsExistingFile_AndReportsMissingOne()
    {
        var mediaRoot = Directory.CreateTempSubdirectory("shotlink-media-");
        var disk = Path.Combine(mediaRoot.FullName, "existing.mp4");
        File.WriteAllText(disk, "media");
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaRoot.FullName);
        try
        {
            var (db, vm) = Create();
            var (_, _, badClip, okClip) = await SeedMissingAsync(db, disk);
            string? revealed = null;
            vm.RevealFile = p => revealed = p;
            var messages = new List<string>();
            vm.StatusChanged += m => messages.Add(m);

            Assert.True(await vm.OpenClipFolderAsync(okClip));
            Assert.Equal(disk, revealed);

            revealed = null;
            Assert.False(await vm.OpenClipFolderAsync(badClip));
            Assert.Null(revealed);
            Assert.Contains(messages, m => m.Contains("missing"));
        }
        finally { mediaRoot.Delete(recursive: true); }
    }
}

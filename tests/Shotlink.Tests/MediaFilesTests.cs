using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>V1-29/30/31: linked indicator, linked/unlinked + search filter, and remove for media files.</summary>
public class MediaFilesTests
{
    private static FolderBrowserViewModel CreateBrowser()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IFileScannerService>());
        return new FolderBrowserViewModel(services.BuildServiceProvider(), NullLogger<FolderBrowserViewModel>.Instance);
    }

    private static async Task<(Guid a, Guid b)> SeedAsync(TestDatabase db)
    {
        await using var context = new ProductionContext(db.Options);
        var a = new FileEntry { FileName = "alpha.mp4", FilePath = "C:/x/alpha.mp4" };
        var b = new FileEntry { FileName = "beta.mp4", FilePath = "C:/x/beta.mp4" };
        var shot = new Shot { Name = "S" };
        context.AddRange(a, b, shot);
        await context.SaveChangesAsync();
        context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = a.Id });
        await context.SaveChangesAsync();
        return (a.Id, b.Id);
    }

    [Fact]
    public async Task LinkAndUnlink_UpdateIsLinkedIndicator_ViaShotList()
    {
        using var db = new TestDatabase();
        var browser = CreateBrowser();
        var shots = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
        shots.LinksChanged += (_, _) => browser.SetLinkedClipIds(shots.GetLinkedClipIds());

        var (a, _) = await SeedAsync(db);
        await shots.LoadShotsAsync();
        browser.ScannedFiles.Add(new FileEntry { FileName = "alpha.mp4", FilePath = "x" });
        var entry = browser.ScannedFiles[0];
        entry.Id = a;
        browser.SetLinkedClipIds(shots.GetLinkedClipIds());
        Assert.True(entry.IsLinked);

        await shots.UnlinkClipFromShotAsync(shots.Shots[0].ShotId, a);
        Assert.False(entry.IsLinked);
        await shots.LinkClipToShotAsync(shots.Shots[0].ShotId, a);
        Assert.True(entry.IsLinked);
    }

    [Fact]
    public void Filter_LinkedUnlinkedAndSearch_And()
    {
        var browser = CreateBrowser();
        var a = new FileEntry { FileName = "alpha.mp4", FilePath = "a" };
        var b = new FileEntry { FileName = "beta.mp4", FilePath = "b" };
        var c = new FileEntry { FileName = "alpine.mp4", FilePath = "c" };
        browser.ScannedFiles.Add(a); browser.ScannedFiles.Add(b); browser.ScannedFiles.Add(c);
        browser.SetLinkedClipIds(new[] { a.Id });

        Assert.Equal(3, browser.FilteredFiles.Count);
        browser.ShowLinked = true;
        Assert.Equal(new[] { a }, browser.FilteredFiles);
        browser.ShowLinked = false; browser.ShowUnlinked = true;
        Assert.Equal(new[] { b, c }, browser.FilteredFiles);
        browser.ShowLinked = true; // both = all
        Assert.Equal(3, browser.FilteredFiles.Count);
        browser.ShowLinked = false;
        browser.MediaSearchQuery = "ALP";
        Assert.Equal(new[] { c }, browser.FilteredFiles);
    }

    [Fact]
    public async Task RemoveFile_DeletesLinksAndEntry_NotDiskFile()
    {
        using var db = new TestDatabase();
        var (a, b) = await SeedAsync(db);
        var disk = Path.GetTempFileName();
        try
        {
            await using (var context = new ProductionContext(db.Options))
            {
                var e = await context.FileEntries.FirstAsync(f => f.Id == a);
                e.FilePath = disk;
                await context.SaveChangesAsync();
            }

            var browser = CreateBrowser();
            var removed = await browser.RemoveFileAsync(a, db.Options);

            Assert.Equal(1, removed);
            await using var verify = new ProductionContext(db.Options);
            Assert.False(await verify.FileEntries.AnyAsync(f => f.Id == a));
            Assert.True(await verify.FileEntries.AnyAsync(f => f.Id == b));
            Assert.Empty(verify.ShotClips);
            Assert.True(File.Exists(disk));
            Assert.Equal(-1, await browser.RemoveFileAsync(a, db.Options));
        }
        finally { File.Delete(disk); }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class MainWindowViewModelTests
{
    [Fact]
    public async Task InitializeAsync_LoadsShots_IntoShotList()
    {
        // Arrange
        using var db = new TestDatabase();

        // Seed a shot so LoadShotsAsync has data to load.
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Seeded Shot" });
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);

        // Act
        await vm.InitializeAsync();

        // Assert: both panels are wired and the shot list is populated from the DB.
        Assert.NotNull(vm.ShotList);
        Assert.NotNull(vm.FolderBrowser);
        Assert.True(vm.ShotList.HasShots);
        Assert.Single(vm.ShotList.Shots);
        Assert.Equal("Seeded Shot", vm.ShotList.Shots[0].Name);
    }

    [Fact]
    public async Task LinkClipCommand_LinksSelectedClipToSelectedShot()
    {
        // Arrange: seed a shot and a clip file entry in the database.
        using var db = new TestDatabase();
        FileEntry fileEntry;
        await using (var context = new ProductionContext(db.Options))
        {
            fileEntry = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.FileEntries.Add(fileEntry);
            context.Shots.Add(new Shot { Name = "Hero Shot" });
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();
        var shotVm = Assert.Single(vm.ShotList.Shots);

        // The button is only enabled once both panes have a selection.
        Assert.False(vm.CanLinkClip);
        vm.FolderBrowser.SelectedFile = fileEntry;
        Assert.False(vm.CanLinkClip);
        vm.ShotList.SelectedShot = shotVm;
        Assert.True(vm.CanLinkClip);

        // Act: press the Link Clip button.
        await vm.LinkClipCommand.ExecuteAsync(null);

        // Assert: link persisted, view models updated, status bar confirms.
        Assert.Contains("Linked", vm.StatusBarMessage);
        Assert.Equal(1, shotVm.ClipCount);
        Assert.Equal("Linked: clip.mp4", shotVm.LastLinkMessage);

        await using (var verify = new ProductionContext(db.Options))
        {
            var link = Assert.Single(await verify.ShotClips.ToListAsync());
            Assert.Equal(fileEntry.Id, link.ClipId);
            Assert.Equal(shotVm.ShotId, link.ShotId);
            Assert.Equal(0, link.Order);
        }

        // Act: pressing again reports the duplicate without failing.
        await vm.LinkClipCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("This clip is already linked to the shot.", vm.StatusBarMessage);
        Assert.Equal(1, shotVm.ClipCount);
    }

    [Fact]
    public async Task LinkClipCommand_DoesNothing_WhenNoSelection()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();

        // Act: no selection in either pane.
        Assert.False(vm.CanLinkClip);
        await vm.LinkClipCommand.ExecuteAsync(null);

        // Assert: nothing changed and no link rows were created.
        Assert.Equal("Ready", vm.StatusBarMessage);
        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.ShotClips.CountAsync());
    }

    private static MainWindowViewModel CreateViewModel(DbContextOptions<ProductionContext> options)
    {
        return new MainWindowViewModel(
            options,
            Substitute.For<IFileScannerService>(),
            NullLogger<MainWindowViewModel>.Instance,
            NullLogger<ShotListViewModel>.Instance,
            NullLogger<FolderBrowserViewModel>.Instance);
    }
}

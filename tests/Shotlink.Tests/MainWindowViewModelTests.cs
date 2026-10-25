using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for the window-level composition of <see cref="MainWindowViewModel"/>: it owns a single
/// transient status bar, funnels child view-model <see cref="BaseViewModel.StatusChanged"/> events
/// into that one message, and coordinates clip-to-shot linking from the current selections.
/// </summary>
public class MainWindowViewModelTests
{
    private static MainWindowViewModel CreateViewModel(DbContextOptions<ProductionContext> options)
    {
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);
        return new MainWindowViewModel(
            options,
            Substitute.For<IFileScannerService>(),
            projectService,
            NullLogger<MainWindowViewModel>.Instance,
            NullLogger<ShotListViewModel>.Instance,
            NullLogger<FolderBrowserViewModel>.Instance,
            NullLogger<ProjectBarViewModel>.Instance);
    }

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

        // Assert: link persisted, view models updated, and the single status bar confirms.
        Assert.Equal("Linked 'clip.mp4' to 'Hero Shot'.", vm.StatusBarMessage);
        Assert.Equal(1, shotVm.ClipCount);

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

        // Capture the status that InitializeAsync left on the single bar; a no-op must not change it.
        var initialStatus = vm.StatusBarMessage;

        // Act: no selection in either pane.
        Assert.False(vm.CanLinkClip);
        await vm.LinkClipCommand.ExecuteAsync(null);

        // Assert: nothing changed and no link rows were created.
        Assert.Equal(initialStatus, vm.StatusBarMessage);
        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.ShotClips.CountAsync());
    }

    [Fact]
    public async Task ChildStatusMessages_FunnelIntoSingleStatusBar()
    {
        // Arrange: a stub scanner that reports one discovered file.
        using var db = new TestDatabase();
        var scanner = Substitute.For<IFileScannerService>();
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);
        var entry = new FileEntry { FileName = "a.mp4" };
        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FileEntry>>(new[] { entry }));

        var vm = new MainWindowViewModel(
            db.Options,
            scanner,
            projectService,
            NullLogger<MainWindowViewModel>.Instance,
            NullLogger<ShotListViewModel>.Instance,
            NullLogger<FolderBrowserViewModel>.Instance,
            NullLogger<ProjectBarViewModel>.Instance);

        // Act: scan from the child folder browser. The child raises its StatusChanged event,
        // which MainWindow subscribes to and writes into the single status bar.
        await vm.FolderBrowser.ScanFolderAsync("/some/path");

        // Assert: the consolidated bottom-center bar shows the child's message.
        Assert.Equal("Found 1 file(s).", vm.StatusBarMessage);
    }

    [Fact]
    public async Task ShotListStatusMessages_FunnelIntoSingleStatusBar()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = CreateViewModel(db.Options);

        // Act: load shots with an empty database so the shot list raises its own status.
        await vm.InitializeAsync();

        // Assert: the single bar carries the child's "No shots yet." message.
        Assert.Equal("No shots yet.", vm.StatusBarMessage);
    }

    [Fact]
    public async Task DeleteShot_RemovesShot_FromShotList_AndDatabase()
    {
        // Arrange: seed two shots.
        using var db = new TestDatabase();
        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Hero Shot" });
            context.Shots.Add(new Shot { Name = "Backup Shot" });
            await context.SaveChangesAsync();
            shotId = context.Shots.First(s => s.Name == "Hero Shot").Id;
        }

        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();
        var hero = Assert.Single(vm.ShotList.Shots, s => s.ShotId == shotId);
        vm.ShotList.SelectedShot = hero;

        // Act: Delete Shot from the Edit menu.
        await vm.DeleteShotCommand.ExecuteAsync(null);

        // Assert: the shot is gone from the panel and the database.
        Assert.Null(vm.ShotList.Shots.FirstOrDefault(s => s.ShotId == shotId));
        Assert.Equal("Deleted shot 'Hero Shot'.", vm.StatusBarMessage);
        await using (var verify = new ProductionContext(db.Options))
        {
            Assert.Equal(1, await verify.Shots.CountAsync());
        }
    }

    [Fact]
    public async Task DeleteShotCommand_NoOp_WhenNoShotSelected()
    {
        // Arrange
        using var db = new TestDatabase();
        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();

        // Act: no shot selected.
        await vm.DeleteShotCommand.ExecuteAsync(null);

        // Assert: nothing reported, nothing deleted.
        Assert.Equal("No shots yet.", vm.StatusBarMessage);
        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.Shots.CountAsync());
    }

    [Fact]
    public void ToggleShowMediaFiles_TogglesFlag()
    {
        var vm = CreateViewModel(new TestDatabase().Options);

        Assert.True(vm.ShowMediaFiles);
        vm.ToggleShowMediaFilesCommand.Execute(null);
        Assert.False(vm.ShowMediaFiles);
    }

    [Fact]
    public void ToggleShowShots_TogglesFlag()
    {
        var vm = CreateViewModel(new TestDatabase().Options);

        Assert.True(vm.ShowShots);
        vm.ToggleShowShotsCommand.Execute(null);
        Assert.False(vm.ShowShots);
    }

    [Fact]
    public void ResetLayout_SetsBothPanesVisible()
    {
        var vm = CreateViewModel(new TestDatabase().Options);
        vm.ToggleShowMediaFilesCommand.Execute(null);
        vm.ToggleShowShotsCommand.Execute(null);
        Assert.False(vm.ShowMediaFiles);
        Assert.False(vm.ShowShots);

        vm.ResetLayout();

        Assert.True(vm.ShowMediaFiles);
        Assert.True(vm.ShowShots);
    }
}

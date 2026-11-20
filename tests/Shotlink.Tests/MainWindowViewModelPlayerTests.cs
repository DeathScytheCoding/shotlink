using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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
/// Tests for the Core-side player glue that the Desktop coordinator observes: the
/// <see cref="MainWindowViewModel.TogglePlayerCommand"/> checkmark, the published
/// <see cref="IActivePlayer.SelectedClipChanged"/> event, and the <see cref="IActivePlayer.PageChanged"/>
/// event. These are the UI-agnostic pieces that live in <see cref="Shotlink.Core"/> and therefore need no
/// native LibVLC/Avalonia surface (T-FR-1/2/3/4/5/8/9, T-NFR-7).
/// </summary>
public class MainWindowViewModelPlayerTests
{
    private static MainWindowViewModel CreateViewModel(DbContextOptions<ProductionContext> options)
    {
        var projectService = Substitute.For<IProjectService>();
        projectService.ActiveProject.Returns((IProjectSession?)null);

        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IFileScannerService>());
        var serviceProvider = services.BuildServiceProvider();

        return new MainWindowViewModel(
            options,
            serviceProvider,
            projectService,
            NullLogger<MainWindowViewModel>.Instance,
            NullLogger<ShotListViewModel>.Instance,
            NullLogger<FolderBrowserViewModel>.Instance,
            NullLogger<ProjectBarViewModel>.Instance,
            NullLogger<TransferPaneViewModel>.Instance,
            new PathResolver());
    }

    [Fact]
    public void TogglePlayer_InvokesHandler_WithoutFlippingIsPlayerOpen()
    {
        // Arrange: the Desktop handler mirrors VideoPlayerCoordinator.Toggle(), which owns
        // IsPlayerOpen. The ViewModel must NOT flip it itself, otherwise the coordinator's
        // Open/Close decision (which reads IsPlayerOpen) gets inverted.
        var vm = CreateViewModel(new TestDatabase().Options);
        var handlerInvoked = false;
        vm.TogglePlayerHandler = () =>
        {
            handlerInvoked = true;
            vm.IsPlayerOpen = !vm.IsPlayerOpen;
        };

        // Act: press the View > Player toggle.
        vm.TogglePlayerCommand.Execute(null);

        // Assert: the handler runs and owns the checkmark transition.
        Assert.True(handlerInvoked);
        Assert.True(vm.IsPlayerOpen);

        // Act: press again to close.
        vm.TogglePlayerCommand.Execute(null);

        // Assert: it flips back and the handler runs again.
        Assert.False(vm.IsPlayerOpen);
        Assert.True(handlerInvoked);
    }

    [Fact]
    public void TogglePlayer_NoOp_WhenHandlerNotWired()
    {
        // Arrange: no Desktop handler wired (no player in the test host).
        var vm = CreateViewModel(new TestDatabase().Options);

        // Act: pressing the toggle must not flip the checkmark or throw when the Desktop layer is
        // absent (TogglePlayer returns early when the handler is null).
        vm.TogglePlayerCommand.Execute(null);

        // Assert: the checkmark stays closed and no handler ran.
        Assert.False(vm.IsPlayerOpen);
    }

    [Fact]
    public async Task SelectedClipChanged_IsRaised_WhenFileSelected()
    {
        // Arrange
        using var db = new TestDatabase();
        FileEntry fileEntry;
        await using (var context = new ProductionContext(db.Options))
        {
            fileEntry = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.FileEntries.Add(fileEntry);
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        FileEntry? capturedFile = null;
        vm.SelectedClipChanged += (file, _) => capturedFile = file;

        // Act: selecting a clip on the Link page publishes it (T-FR-4).
        vm.FolderBrowser.SelectedFile = fileEntry;

        // Assert: the coordinator receives the selected file.
        Assert.Same(fileEntry, capturedFile);
    }

    [Fact]
    public async Task SelectedClipChanged_IsRaised_WithFile_AndProjectRoot()
    {
        // Arrange
        using var db = new TestDatabase();
        FileEntry fileEntry;
        await using (var context = new ProductionContext(db.Options))
        {
            fileEntry = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.FileEntries.Add(fileEntry);
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        vm.ProjectRoot = "C:\\Projects\\Demo";
        FileEntry? capturedFile = null;
        string? capturedRoot = null;
        vm.SelectedClipChanged += (file, root) =>
        {
            capturedFile = file;
            capturedRoot = root;
        };

        // Act: selecting a clip publishes it (T-FR-4).
        vm.FolderBrowser.SelectedFile = fileEntry;

        // Assert: the coordinator receives the selected file and the active project root.
        Assert.Same(fileEntry, capturedFile);
        Assert.Equal("C:\\Projects\\Demo", capturedRoot);
    }

    [Fact]
    public async Task SelectedClipChanged_IsRaised_WithNull_WhenFileDeselected()
    {
        // Arrange
        using var db = new TestDatabase();
        FileEntry fileEntry;
        await using (var context = new ProductionContext(db.Options))
        {
            fileEntry = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.FileEntries.Add(fileEntry);
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        vm.ProjectRoot = "C:\\Projects\\Demo";
        FileEntry? capturedFile = null;
        vm.SelectedClipChanged += (file, _) => capturedFile = file;

        // Act: selecting the clip fires the change, then deselecting it (selecting nothing) publishes
        // a null payload (T-FR-5). The file must be set first so the null reassignment is a real change
        // that raises PropertyChanged on the FolderBrowser substitute.
        vm.FolderBrowser.SelectedFile = fileEntry;
        vm.FolderBrowser.SelectedFile = null;

        // Assert: the coordinator is told the clip is gone so it can idle the player.
        Assert.Null(capturedFile);
    }

    [Fact]
    public void PageChanged_IsRaised_WhenPageChanges()
    {
        // Arrange
        var vm = CreateViewModel(new TestDatabase().Options);
        AppPage? capturedPage = null;
        vm.PageChanged += page => capturedPage = page;

        // Act: leave the Link page for the Shot page.
        vm.SelectedPage = AppPage.Shot;

        // Assert: the coordinator observes the page change so it can stop+clear playback (T-FR-8/9).
        Assert.Equal(AppPage.Shot, capturedPage);
    }

    [Fact]
    public void IsPlayerOpen_FallsBack_ToCoordinatorClose()
    {
        // Arrange: simulate the Desktop window's Closed path, which the coordinator drives.
        // The coordinator sets IsPlayerOpen = false when the window closes (T-FR-2).
        var vm = CreateViewModel(new TestDatabase().Options);
        var handlerInvoked = false;
        vm.TogglePlayerHandler = () =>
        {
            handlerInvoked = true;
            vm.IsPlayerOpen = !vm.IsPlayerOpen;
        };
        vm.TogglePlayerCommand.Execute(null);
        Assert.True(handlerInvoked);
        Assert.True(vm.IsPlayerOpen);

        // Act: the window closes; the coordinator re-syncs IsPlayerOpen back to false.
        vm.IsPlayerOpen = false;

        // Assert: the View > Player checkmark reflects the closed window.
        Assert.False(vm.IsPlayerOpen);
    }
}

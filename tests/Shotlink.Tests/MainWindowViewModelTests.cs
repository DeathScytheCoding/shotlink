using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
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
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransferAndExports_ResolveMovedProjectOrStaleHint(bool moveProject)
    {
        using var folder = new TempFolder();
        using var initialDatabase = new TestDatabase();
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(folder.Path, "recent.json"));
        var service = new ProjectService(recent, NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver), resolver);
        var oldRoot = Directory.CreateDirectory(Path.Combine(folder.Path, "old")).FullName;
        var created = await service.CreateAsync("Project", oldRoot);
        Assert.True(created.Success, created.Message);
        var session = created.Session!;
        var media = Directory.CreateDirectory(Path.Combine(oldRoot, "media")).FullName;
        var original = Path.Combine(media, "clip.mp4");
        await File.WriteAllTextAsync(original, "original bytes");
        var shot = new Shot { Name = "Shot" };
        var entry = new FileEntry
        {
            FileName = "clip.mp4", FilePath = original,
            RelativePathHint = moveProject ? "media/clip.mp4" : "missing/clip.mp4"
        };
        await using (var context = new ProductionContext(session.Options))
        {
            context.AddRange(shot, entry);
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = entry.Id, Order = 0 });
            await context.SaveChangesAsync();
        }
        await service.CloseAsync();
        var root = moveProject ? Path.Combine(folder.Path, "moved") : oldRoot;
        var projectPath = moveProject ? Path.Combine(root, Path.GetFileName(session.ProjectPath!)) : session.ProjectPath!;
        if (moveProject)
            Directory.Move(oldRoot, root);
        var expected = Path.Combine(root, "media", "clip.mp4");

        using var vm = CreateViewModel(initialDatabase.Options, service, resolver);
        Assert.True(await vm.ProjectBar.OpenProjectFromPathAsync(projectPath));
        await vm.SetProjectSessionAsync(service.ActiveProject);
        await vm.ApproveMediaRootAsync(root);
        var selected = Assert.Single(vm.ShotList.Shots);
        await vm.TransferPane.LoadForSelectedShotAsync(selected, root);
        var clip = Assert.Single(vm.TransferPane.Clips);
        Assert.False(clip.IsMissing);
        Assert.Equal(expected, clip.ResolvedFilePath);

        var jsonPath = Path.Combine(folder.Path, "manifest.json");
        await vm.TransferPane.ExportAsync(new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance),
            jsonPath, CancellationToken.None, ManifestPrivacyMode.Full);
        using var json = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
        var exported = json.RootElement.GetProperty("bins")[0].GetProperty("clips")[0];
        Assert.Equal(expected.Replace('\\', '/'), exported.GetProperty("path").GetString());
        var copy = await new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, resolver)
            .ExportAsync(service.ActiveProject!.Options, Path.Combine(folder.Path, "output"), "Delivery");
        Assert.Equal(1, copy.CopiedCount);
        Assert.Equal("original bytes", await File.ReadAllTextAsync(
            Directory.GetFiles(Path.Combine(folder.Path, "output"), "clip.mp4", SearchOption.AllDirectories).Single()));
        await service.CloseAsync();
    }

    [Fact]
    public async Task TransferFollowsProjectSwitchCloseAndReopen()
    {
        using var folder = new TempFolder();
        using var initialDatabase = new TestDatabase();
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(folder.Path, "recent.json"));
        var service = new ProjectService(recent, NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver), resolver);
        var first = (await service.CreateAsync("First", Path.Combine(folder.Path, "first"))).Session!;
        await using (var context = new ProductionContext(first.Options))
        {
            context.Shots.Add(new Shot { Name = "First shot" });
            await context.SaveChangesAsync();
        }
        var second = (await service.CreateAsync("Second", Path.Combine(folder.Path, "second"))).Session!;
        await using (var context = new ProductionContext(second.Options))
        {
            context.Shots.Add(new Shot { Name = "Second shot" });
            await context.SaveChangesAsync();
        }
        await service.CloseAsync();
        using var vm = CreateViewModel(initialDatabase.Options, service, resolver);

        Assert.True(await vm.ProjectBar.OpenProjectFromPathAsync(first.ProjectPath!));
        await vm.SetProjectSessionAsync(service.ActiveProject);
        Assert.Equal("First shot", Assert.Single(vm.ShotList.Shots).Name);
        Assert.Equal(first.ProjectRoot, vm.TransferPane.ProjectRoot);
        Assert.True(await vm.ProjectBar.OpenProjectFromPathAsync(second.ProjectPath!));
        await vm.SetProjectSessionAsync(service.ActiveProject);
        Assert.Equal("Second shot", Assert.Single(vm.ShotList.Shots).Name);
        Assert.Equal(second.ProjectRoot, vm.TransferPane.ProjectRoot);
        await service.CloseAsync();
        await vm.SetProjectSessionAsync(null);
        Assert.Empty(vm.ShotList.Shots);
        Assert.Empty(vm.TransferPane.Clips);
        Assert.Null(vm.TransferPane.ProjectRoot);
        Assert.True(await vm.ProjectBar.OpenProjectFromPathAsync(first.ProjectPath!));
        await vm.SetProjectSessionAsync(service.ActiveProject);
        Assert.Equal("First shot", Assert.Single(vm.ShotList.Shots).Name);
        Assert.Equal(first.ProjectRoot, vm.TransferPane.ProjectRoot);
        await service.CloseAsync();
    }

    private sealed class CapturingLogger<T>(List<string> messages) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            messages.Add(formatter(state, exception));
            if (exception is not null)
                messages.Add(exception.ToString());
        }
    }

    internal static MainWindowViewModel CreateViewModel(DbContextOptions<ProductionContext> options,
        IProjectService? projectService = null, PathResolver? pathResolver = null)
    {
        if (projectService is null)
        {
            projectService = Substitute.For<IProjectService>();
            projectService.ActiveProject.Returns((IProjectSession?)null);
        }

        // FolderBrowserViewModel resolves the stateless IFileScannerService from this provider. No
        // test exercises a scan, so the mock's behavior is never exercised here.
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
            pathResolver ?? new PathResolver());
   }

    [Fact]
    public async Task SaveAsInSameFolderPreservesApprovalsUntilAnotherProjectIsOpened()
    {
        using var folder = new TempFolder();
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(folder.Path, "recent.json"));
        var service = new ProjectService(recent, NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver), resolver);
        var first = (await service.CreateAsync("First", folder.Path)).Session!;
        using var vm = CreateViewModel(first.Options, service, resolver);
        var clipPath = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(clipPath, "clip");
        resolver.AccessPolicy.ApproveFile(clipPath, first.ProjectRoot);
        await using (var context = new ProductionContext(first.Options))
        {
            context.FileEntries.Add(new FileEntry { FileName = "clip.mp4", FilePath = clipPath });
            await context.SaveChangesAsync();
        }

        var saved = await service.SaveAsAsync(Path.Combine(folder.Path, "Copy.shotlink"));

        Assert.True(saved.Success, saved.Message);
        Assert.Equal(first.ProjectId, saved.Session!.ProjectId);
        await using (var copy = new ProductionContext(saved.Session.Options))
        {
            var clip = await copy.FileEntries.SingleAsync();
            Assert.True(resolver.Resolve(clip, saved.Session.ProjectRoot).Exists);
        }

        Assert.True((await service.OpenAsync(first.ProjectPath!)).Success);
        Assert.False(resolver.AccessPolicy.IsApproved(clipPath, first.ProjectRoot));
    }

    [Fact]
    public async Task SwitchingProjectsInSameFolderRevokesPreviousMediaApprovals()
    {
        using var folder = new TempFolder();
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(folder.Path, "recent.json"));
        var service = new ProjectService(recent, NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver), resolver);

        var first = await service.CreateAsync("First", folder.Path);
        Assert.True(first.Success);
        using var vm = CreateViewModel(first.Session!.Options, service, resolver);
        var approvedMedia = Path.Combine(folder.Path, "media");
        resolver.AccessPolicy.ApproveRoot(approvedMedia, first.Session.ProjectRoot);
        Assert.True(resolver.AccessPolicy.IsApproved(Path.Combine(approvedMedia, "clip.mp4"), folder.Path));

        var second = await service.CreateAsync("Second", folder.Path);

        Assert.True(second.Success);
        Assert.False(resolver.AccessPolicy.IsApproved(Path.Combine(approvedMedia, "clip.mp4"), folder.Path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpenLegacyProject_LoadsShotsAndLinksOnlyAfterAcceptedUpgrade(bool accept)
    {
        using var folder = new TempFolder();
        var resolver = new PathResolver();
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(folder.Path, "recent.json"));
        var logs = new List<string>();
        var service = new ProjectService(recent, new CapturingLogger<ProjectService>(logs),
            new ProjectExporter(new CapturingLogger<ProjectExporter>(logs), resolver), resolver);
        var legacy = (await service.CreateAsync("Legacy", folder.Path)).Session!;
        var shotId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        await using (var context = new ProductionContext(legacy.Options))
        {
            var shot = new Shot { Id = shotId, Name = "Legacy shot", Notes = "Keep this note" };
            var file = new FileEntry { Id = fileId, FileName = "legacy.mp4", FilePath = Path.Combine(folder.Path, "legacy.mp4") };
            context.AddRange(shot, file);
            await context.SaveChangesAsync();
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = file.Id });
            await context.SaveChangesAsync();
            await context.GetService<IMigrator>().MigrateAsync("20261023040226_004_ShotlinkProjectManifest_MediaFolderHint");
            await context.Database.ExecuteSqlRawAsync("UPDATE ProjectManifests SET FormatVersion = 1");
        }

        await service.CloseAsync();
        using var vm = CreateViewModel(legacy.Options, service);
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.ShotList.LinksChanged += (_, _) =>
        {
            if (vm.ShotList.FilteredShots.Any(shot => shot.ShotId == shotId))
                loaded.TrySetResult();
        };
        var prompted = false;
        vm.ProjectBar.ShowLegacyProjectWarning = _ =>
        {
            prompted = true;
            Assert.Null(service.ActiveProject);
            Assert.Empty(vm.ShotList.Shots);
            return Task.FromResult(accept);
        };

        var openResult = await vm.ProjectBar.OpenProjectFromPathAsync(legacy.ProjectPath!);
        Assert.True(openResult == accept, string.Join(Environment.NewLine, logs));
        Assert.True(prompted);

        if (accept)
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(legacy.ProjectId, service.ActiveProject!.ProjectId);
            var shot = Assert.Single(vm.ShotList.FilteredShots);
            Assert.Equal(shotId, shot.ShotId);
            Assert.Equal("Legacy shot", shot.Name);
            Assert.Equal("Keep this note", shot.Notes);
            var clip = Assert.Single(shot.LinkedClips);
            Assert.Equal(fileId, clip.ClipId);
            Assert.Equal("legacy.mp4", clip.FileName);
        }
        else
        {
            Assert.Null(service.ActiveProject);
            Assert.Empty(vm.ShotList.FilteredShots);
            await using var context = new ProductionContext(legacy.Options);
            Assert.Equal(1, (await context.ProjectManifests.SingleAsync()).FormatVersion);
        }
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task DeleteShot_AsksForConfirmation_AndOnlyDeletesWhenConfirmed(bool confirm, int remaining)
    {
        using var db = new TestDatabase();
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Doomed" });
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();
        vm.ShotList.SelectedShot = vm.ShotList.Shots[0];
        vm.ConfirmAsync = (_, _, _) => Task.FromResult(confirm);

        await vm.DeleteShotAsync();

        Assert.Equal(remaining, vm.ShotList.Shots.Count);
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

    [Fact]
    public void SelectedPage_DefaultsToLink()
    {
        var vm = CreateViewModel(new TestDatabase().Options);
        Assert.Equal(AppPage.Link, vm.SelectedPage);
    }

    [Fact]
    public void SelectingPage_SetsSelectedPage()
    {
        var vm = CreateViewModel(new TestDatabase().Options);
        vm.SelectedPage = AppPage.Transfer;
        Assert.Equal(AppPage.Transfer, vm.SelectedPage);
    }

    [Theory]
    [InlineData(AppPage.Shot)]
    [InlineData(AppPage.Link)]
    [InlineData(AppPage.Transfer)]
    public void SelectedPage_CanSwitchToEachPage(AppPage page)
    {
        var vm = CreateViewModel(new TestDatabase().Options);

        vm.SelectedPage = page;

        Assert.Equal(page, vm.SelectedPage);
    }

    [Theory]
    [InlineData(AppPage.Shot)]
    [InlineData(AppPage.Link)]
    [InlineData(AppPage.Transfer)]
    public void SwitchingPage_KeepsSameShotListInstance(AppPage page)
    {
        var vm = CreateViewModel(new TestDatabase().Options);

        // The shot list is composed once at construction; switching pages must not replace it
        // with a copy (the Shot and Transfer pages share the same pane/selection).
        var original = vm.ShotList;

        vm.SelectedPage = page;

        Assert.Same(original, vm.ShotList);
    }

    [Theory]
    [InlineData(AppPage.Shot)]
    [InlineData(AppPage.Link)]
    [InlineData(AppPage.Transfer)]
    public async Task SwitchingPage_DoesNotResetSelectedShot(AppPage page)
    {
        using var db = new TestDatabase();
        // Seed a shot so InitializeAsync has data to load.
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Seeded Shot" });
            await context.SaveChangesAsync();
        }

        var vm = CreateViewModel(db.Options);
        await vm.InitializeAsync();
        var shot = Assert.Single(vm.ShotList.Shots);
        vm.ShotList.SelectedShot = shot;

        // Switching pages must not clear or replace the current selection.
        vm.SelectedPage = page;

        Assert.Same(shot, vm.ShotList.SelectedShot);
    }
}

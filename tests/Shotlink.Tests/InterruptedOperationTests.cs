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
/// Covers saves, exports and scans that are cancelled, or whose project is closed, partway through.
/// </summary>
public sealed class InterruptedOperationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static DbContextOptions<ProductionContext> Options(string path) =>
        new DbContextOptionsBuilder<ProductionContext>().UseSqlite($"Data Source={path};Pooling=False").Options;

    private static ProjectService CreateService(TempFolder folder, PathResolver resolver, Action<string>? stage = null) =>
        new(new RecentProjectStore(NullLogger<RecentProjectStore>.Instance, Path.Combine(folder.Path, "recent.json")),
            NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, resolver, PhysicalProjectFileOperations.Instance, stage),
            resolver);

    private static async Task AddShotAsync(DbContextOptions<ProductionContext> options, string name)
    {
        await using var context = new ProductionContext(options);
        context.Shots.Add(new Shot { Name = name });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task SaveAs_LeftoverWalBesideDestinationDoesNotReachTheSavedCopy()
    {
        using var folder = new TempFolder();
        var service = CreateService(folder, new PathResolver(new MediaPathAccessPolicy()));
        var old = (await service.CreateAsync("Destination", folder.Path)).Session!;
        var destination = old.ProjectPath!;

        // Reproduce the files a crashed session leaves behind: committed pages still in the WAL.
        var crashed = Path.Combine(folder.Path, "crashed");
        Directory.CreateDirectory(crashed);
        await using (var context = new ProductionContext(old.Options))
        {
            await context.Database.OpenConnectionAsync();
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=wal; PRAGMA wal_autocheckpoint=0;");
            context.Shots.Add(new Shot { Name = "Old destination shot" });
            await context.SaveChangesAsync();
            foreach (var suffix in new[] { "", "-wal" })
                File.Copy(destination + suffix, Path.Combine(crashed, "copy" + suffix));
        }
        await service.CloseAsync();
        foreach (var suffix in new[] { "", "-wal" })
            File.Copy(Path.Combine(crashed, "copy" + suffix), destination + suffix, overwrite: true);
        Assert.True(new FileInfo(destination + "-wal").Length > 0);

        var source = (await service.CreateAsync("Source", folder.Path)).Session!;
        await AddShotAsync(source.Options, "Source shot");
        var result = await service.SaveAsAsync(destination);

        Assert.True(result.Success, result.Message);
        await using var saved = new ProductionContext(Options(destination));
        Assert.Equal("Source shot", Assert.Single(await saved.Shots.ToListAsync()).Name);
    }

    [Fact]
    public async Task CancelledScan_ReportsCancellationInsteadOfAnError()
    {
        var options = new DbContextOptionsBuilder<ProductionContext>().Options;
        var scanner = Substitute.For<IFileScannerService>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<FileScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        scanner.ScanFilesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>(), "root", options, ScanMode.Add)
            .Returns(_ => { started.TrySetResult(); return release.Task; });
        var browser = new FolderBrowserViewModel(new ServiceCollection().AddSingleton(scanner).BuildServiceProvider(),
            NullLogger<FolderBrowserViewModel>.Instance);
        var messages = new List<string>();
        browser.StatusChanged += messages.Add;

        var adding = browser.AddVideoFilesAsync(["clip.mp4"], "root", options);
        await started.Task.WaitAsync(Timeout);
        var cancelling = browser.CancelScanAsync();
        // The scanner stops between files and returns what it had.
        release.SetResult(new FileScanResult([], []));
        await Task.WhenAll(adding, cancelling).WaitAsync(Timeout);

        Assert.DoesNotContain(messages, message => message.StartsWith("Could not", StringComparison.Ordinal));
        Assert.Contains(messages, message => message.Contains("cancelled", StringComparison.Ordinal));
        Assert.False(browser.IsScanning);
        Assert.True(browser.CanScan);
    }

    [Fact]
    public async Task ProjectMessages_ReachTheWindowStatusBar()
    {
        using var folder = new TempFolder();
        using var database = new TestDatabase();
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var service = CreateService(folder, resolver);
        Assert.True((await service.CreateAsync("Source", folder.Path)).Success);
        using var vm = MainWindowViewModelTests.CreateViewModel(database.Options, service, resolver);
        vm.ProjectBar.SaveAsProjectHandler = () =>
            Task.FromResult<string?>(Path.Combine(folder.Path, "missing-folder", "Copy.shotlink"));

        await vm.ProjectBar.SaveAs();

        Assert.StartsWith("Could not save project", vm.StatusBarMessage);
    }

    [Fact]
    public async Task ClosingDuringSaveAs_LeavesNoMediaApprovalsBehind()
    {
        using var folder = new TempFolder();
        var policy = new MediaPathAccessPolicy();
        var resolver = new PathResolver(policy);
        ProjectService service = null!;
        service = CreateService(folder, resolver, stage =>
        {
            if (stage == "validation") service.CloseAsync().GetAwaiter().GetResult();
        });
        var session = (await service.CreateAsync("Source", folder.Path)).Session!;
        var media = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(media, "bytes");
        policy.ApproveFile(media, folder.Path);
        await using (var context = new ProductionContext(session.Options))
        {
            context.FileEntries.Add(new FileEntry { FileName = "clip.mp4", FilePath = media });
            await context.SaveChangesAsync();
        }
        var destination = Directory.CreateDirectory(Path.Combine(folder.Path, "copy")).FullName;

        var result = await Task.Run(() => service.SaveAsAsync(Path.Combine(destination, "Copy.shotlink"))).WaitAsync(Timeout);

        Assert.False(result.Success);
        Assert.Null(service.ActiveProject);
        Assert.False(policy.IsApproved(media, destination));
    }

    [Fact]
    public async Task SaveAs_RefusesALocationWithAnotherProjectsUnfinishedFiles()
    {
        using var folder = new TempFolder();
        var service = CreateService(folder, new PathResolver(new MediaPathAccessPolicy()));
        var source = (await service.CreateAsync("Source", folder.Path)).Session!;
        var destination = Path.Combine(folder.Path, "Copy.shotlink");
        await File.WriteAllTextAsync(destination + "-wal", "pages of a project that is gone");

        var result = await service.SaveAsAsync(destination);

        Assert.False(result.Success);
        Assert.Contains("Choose another name", result.Message);
        Assert.False(File.Exists(destination));
        Assert.Equal("pages of a project that is gone", await File.ReadAllTextAsync(destination + "-wal"));
        Assert.Same(source, service.ActiveProject);
        AssertNoStagedFiles(folder.Path);
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("migration")]
    [InlineData("validation")]
    public async Task SaveAs_CancelledAtAnyStageKeepsBothProjects(string cancelAt)
    {
        using var folder = new TempFolder();
        using var cancellation = new CancellationTokenSource();
        var armed = false;
        var service = CreateService(folder, new PathResolver(new MediaPathAccessPolicy()), stage =>
        {
            if (armed && stage == cancelAt) cancellation.Cancel();
        });
        var destination = (await service.CreateAsync("Destination", folder.Path)).Session!.ProjectPath!;
        var previous = await File.ReadAllBytesAsync(destination);
        var source = (await service.CreateAsync("Source", folder.Path)).Session!;
        armed = true;

        var result = await service.SaveAsAsync(destination, cancellation.Token);

        Assert.False(result.Success);
        Assert.Contains("cancelled", result.Message);
        Assert.Same(source, service.ActiveProject);
        Assert.Equal(previous, await File.ReadAllBytesAsync(destination));
        AssertNoStagedFiles(folder.Path);
    }

    [Fact]
    public async Task Create_FailurePartwayLeavesNoProjectFileAndCanBeRetried()
    {
        using var folder = new TempFolder();
        var fail = true;
        var service = CreateService(folder, new PathResolver(new MediaPathAccessPolicy()), stage =>
        {
            if (fail && stage == "migration") throw new IOException("Injected failure.");
        });

        Assert.False((await service.CreateAsync("Project", folder.Path)).Success);
        Assert.Empty(Directory.EnumerateFiles(folder.Path, "*.shotlink*"));

        fail = false;
        var retried = await service.CreateAsync("Project", folder.Path);
        Assert.True(retried.Success, retried.Message);
    }

    [Fact]
    public async Task ClosingDuringUpgrade_KeepsRecoveryCopyAndStaysClosed()
    {
        using var folder = new TempFolder();
        ProjectService service = null!;
        var armed = false;
        service = CreateService(folder, new PathResolver(new MediaPathAccessPolicy()), stage =>
        {
            if (armed && stage == "migration") service.CloseAsync().GetAwaiter().GetResult();
        });
        var session = (await service.CreateAsync("Legacy", folder.Path)).Session!;
        await using (var context = new ProductionContext(session.Options))
        {
            (await context.ProjectManifests.SingleAsync()).FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion - 1;
            await context.SaveChangesAsync();
        }
        await service.CloseAsync();
        var legacy = await File.ReadAllBytesAsync(session.ProjectPath!);
        Assert.True((await service.OpenAsync(session.ProjectPath!)).IsLegacyStore);
        armed = true;

        var result = await service.UpgradeAsync().WaitAsync(Timeout);

        Assert.False(result.Success);
        Assert.Null(service.ActiveProject);
        var recovery = Assert.Single(Directory.GetFiles(folder.Path, "*.pre-upgrade-*"));
        Assert.Contains(recovery, result.Message);
        Assert.Equal(legacy, await File.ReadAllBytesAsync(recovery));
        armed = false;
        var reopened = await service.OpenAsync(session.ProjectPath!);
        Assert.True(reopened.Success && !reopened.IsLegacyStore, reopened.Message);
    }

    [Fact]
    public async Task SaveAs_WaitsForARunningMediaScan()
    {
        var service = Substitute.For<IProjectService>();
        var bar = new ProjectBarViewModel(service, NullLogger<ProjectBarViewModel>.Instance)
        {
            IsMediaScanRunning = () => true,
            SaveAsProjectHandler = () => throw new InvalidOperationException("The picker must not open."),
        };

        await bar.SaveAs();

        await service.DidNotReceiveWithAnyArgs().SaveAsAsync(default!);
        Assert.Contains("media scan", bar.StatusBarMessage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingOrExitingMidCopy_RemovesThePartialFileAndKeepsFinishedOnes(bool exit)
    {
        using var folder = new TempFolder();
        using var database = new TestDatabase();
        var policy = new MediaPathAccessPolicy();
        var media = new StallingMediaFileSystem("second.mp4");
        var resolver = new PathResolver(policy, media);
        var service = CreateService(folder, resolver);
        var session = (await service.CreateAsync("Source", folder.Path)).Session!;
        using var vm = MainWindowViewModelTests.CreateViewModel(database.Options, service, resolver);
        await using (var context = new ProductionContext(session.Options))
        {
            var shot = new Shot { Name = "Shot" };
            context.Shots.Add(shot);
            foreach (var (name, order) in new[] { ("first.mp4", 0), ("second.mp4", 1), ("third.mp4", 2) })
            {
                var path = Path.Combine(folder.Path, name);
                await File.WriteAllTextAsync(path, name);
                policy.ApproveFile(path, folder.Path);
                var entry = new FileEntry { FileName = name, FilePath = path };
                context.FileEntries.Add(entry);
                context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = entry.Id, Order = order });
            }
            await context.SaveChangesAsync();
        }
        var output = Path.Combine(folder.Path, "output");
        var copying = vm.ProjectBar.Operations.RunAsync(token => Task.Run(() =>
            new ClipFolderExporter(null, resolver).ExportAsync(session.Options, output, "Delivery", token)),
            belongsToProject: true);
        await media.Stalled.Task.WaitAsync(Timeout);
        Assert.Equal(2, Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length);

        if (exit)
            Assert.True(await vm.StopRunningWorkAsync(Timeout));
        else
            await vm.ProjectBar.CloseProject();

        // After exit's wait returns, the cleanup must already be done.
        if (exit)
            Assert.Equal("first.mp4", Path.GetFileName(Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories))));
        var result = (await Assert.ThrowsAsync<ClipExportCanceledException>(() => copying.WaitAsync(Timeout))).PartialResult;
        Assert.Equal(1, result.CopiedCount);
        Assert.Equal(2, result.CancelledCount);
        Assert.Equal(0, result.ErrorsCount);
        var delivered = Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.Equal("first.mp4", await File.ReadAllTextAsync(delivered));
    }

    [Fact]
    public async Task CopyToFolders_ReadFailureRemovesOnlyThePartialFileAndContinues()
    {
        using var folder = new TempFolder();
        var policy = new MediaPathAccessPolicy();
        var media = new StallingMediaFileSystem("broken.mp4", fail: true);
        var resolver = new PathResolver(policy, media);
        var service = CreateService(folder, resolver);
        var session = (await service.CreateAsync("Source", folder.Path)).Session!;
        await using (var context = new ProductionContext(session.Options))
        {
            var shot = new Shot { Name = "Shot" };
            context.Shots.Add(shot);
            foreach (var (name, order) in new[] { ("broken.mp4", 0), ("good.mp4", 1) })
            {
                var path = Path.Combine(folder.Path, name);
                await File.WriteAllTextAsync(path, name);
                policy.ApproveFile(path, folder.Path);
                var entry = new FileEntry { FileName = name, FilePath = path };
                context.FileEntries.Add(entry);
                context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = entry.Id, Order = order });
            }
            await context.SaveChangesAsync();
        }

        var output = Path.Combine(folder.Path, "output");
        var result = await new ClipFolderExporter(null, resolver).ExportAsync(session.Options, output, "Delivery");

        Assert.Equal((1, 1), (result.CopiedCount, result.ErrorsCount));
        Assert.Equal("good.mp4", Path.GetFileName(Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories))));
    }

    [Fact]
    public async Task CopyToFolders_CancelledBeforeStartingLeavesNoDeliveryFolder()
    {
        using var folder = new TempFolder();
        using var database = new TestDatabase();
        var output = Path.Combine(folder.Path, "output");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new ClipFolderExporter(null, new PathResolver(new MediaPathAccessPolicy()))
                .ExportAsync(database.Options, output, "Delivery", new CancellationToken(canceled: true)));

        Assert.False(Directory.Exists(Path.Combine(output, "Delivery")));
    }

    [Fact]
    public async Task OperationTracker_StopRefusesNewWorkAndReportsWorkThatWillNotEnd()
    {
        var tracker = new OperationTracker();
        var stuck = new TaskCompletionSource<bool>();
        var running = tracker.RunAsync(_ => stuck.Task, belongsToProject: true);
        Assert.True(tracker.HasProjectWork);

        Assert.False(await tracker.StopAsync(TimeSpan.FromMilliseconds(50)));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            tracker.RunAsync(_ => Task.FromResult(true), belongsToProject: false));

        stuck.SetResult(true);
        Assert.True(await running);
        Assert.False(tracker.HasProjectWork);
    }

    private static void AssertNoStagedFiles(string folder) =>
        Assert.DoesNotContain(Directory.EnumerateFiles(folder), path =>
            Path.GetFileName(path).StartsWith(".shotlink-temp-", StringComparison.Ordinal));

    /// <summary>Delivers a few bytes of one file, then waits for cancellation or fails.</summary>
    private sealed class StallingMediaFileSystem(string fileName, bool fail = false) : IMediaFileSystem
    {
        private readonly MediaFileSystem _inner = new();
        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FileExists(string path) => _inner.FileExists(path);
        public bool DirectoryExists(string path) => _inner.DirectoryExists(path);
        public FileAttributes GetAttributes(string path) => _inner.GetAttributes(path);
        public IEnumerable<string> EnumerateFiles(string path, string pattern, EnumerationOptions options) =>
            _inner.EnumerateFiles(path, pattern, options);
        public IEnumerable<string> EnumerateDirectories(string path, string pattern, EnumerationOptions options) =>
            _inner.EnumerateDirectories(path, pattern, options);
        public MediaFileMetadata GetMetadata(string path) => _inner.GetMetadata(path);
        public Stream OpenRead(string path) => Path.GetFileName(path) == fileName
            ? new StallingStream(Stalled, fail)
            : _inner.OpenRead(path);
    }

    private sealed class StallingStream(TaskCompletionSource stalled, bool fail) : MemoryStream(new byte[16])
    {
        public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
        {
            await destination.WriteAsync(new byte[4], cancellationToken);
            await destination.FlushAsync(cancellationToken);
            if (fail) throw new IOException("Injected read failure.");
            stalled.TrySetResult();
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        }
    }
}

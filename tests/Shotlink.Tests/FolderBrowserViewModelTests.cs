using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Xunit;

namespace Shotlink.Tests;

public sealed class FolderBrowserViewModelTests
{
    [Fact]
    public async Task RefreshMetadata_OnlyScansRelinkedIdsWhenProvided()
    {
        var options = new DbContextOptionsBuilder<ProductionContext>().Options;
        var scanner = Substitute.For<IFileScannerService>();
        var first = new FileEntry { Id = Guid.NewGuid(), FilePath = "first.mp4" };
        var second = new FileEntry { Id = Guid.NewGuid(), FilePath = "second.mp4" };
        scanner.LoadFilesAsync(options, "root", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FileEntry>>(new[] { first, second }));
        scanner.ScanFilesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>(), "root",
                options, ScanMode.Refresh)
            .Returns(Task.FromResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>())));
        var services = new ServiceCollection();
        services.AddSingleton(scanner);
        var browser = new FolderBrowserViewModel(services.BuildServiceProvider(),
            NullLogger<FolderBrowserViewModel>.Instance);
        await browser.LoadProjectFilesAsync(options, "root");

        await browser.RefreshMetadataAsync("root", options, new[] { second.Id });

        await scanner.Received(1).ScanFilesAsync(
            Arg.Is<IEnumerable<string>>(paths => paths.SequenceEqual(new[] { "second.mp4" })),
            Arg.Any<CancellationToken>(), "root", options, ScanMode.Refresh);
    }

    [Fact]
    public async Task AddFromPreviousProjectCannotReplaceCurrentProjectMediaAfterLateLoad()
    {
        var options = new DbContextOptionsBuilder<ProductionContext>().Options;
        var scanner = Substitute.For<IFileScannerService>();
        var oldLoadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldLoad = new TaskCompletionSource<IReadOnlyList<FileEntry>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        scanner.ScanFilesAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<CancellationToken>(), "old-root",
                options, ScanMode.Add)
            .Returns(Task.FromResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>())));
        scanner.LoadFilesAsync(options, "old-root", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                oldLoadStarted.TrySetResult();
                return oldLoad.Task;
            });
        var currentProjectEntry = new FileEntry { FileName = "current.mp4", FilePath = "new-root/current.mp4" };
        scanner.LoadFilesAsync(options, "new-root", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FileEntry>>(new[] { currentProjectEntry }));

        var services = new ServiceCollection();
        services.AddSingleton(scanner);
        var browser = new FolderBrowserViewModel(services.BuildServiceProvider(),
            NullLogger<FolderBrowserViewModel>.Instance);

        var addTask = browser.AddVideoFilesAsync(new[] { "selected.mp4" }, "old-root", options);
        await oldLoadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await browser.LoadProjectFilesAsync(options, "new-root");
        Assert.Same(currentProjectEntry, Assert.Single(browser.ScannedFiles));

        oldLoad.TrySetResult(new[] { new FileEntry { FileName = "stale.mp4", FilePath = "old-root/stale.mp4" } });
        await addTask;

        Assert.Same(currentProjectEntry, Assert.Single(browser.ScannedFiles));
    }
}

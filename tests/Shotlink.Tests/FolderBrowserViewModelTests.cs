using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Xunit;

namespace Shotlink.Tests;

public class FolderBrowserViewModelTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ScanFolderAsync_RaisesStatus_WhenPathIsNullOrWhitespace(string? path)
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        // Act (null is passed intentionally to exercise the null-input guard).
        await vm.ScanFolderAsync(path!);

        // Assert: status raised and the scanner was never called.
        Assert.Equal("Please enter a folder path.", captured[^1]);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        await scanner.DidNotReceive()
            .ScanFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScanFolderAsync_PopulatesScannedFiles_OnSuccess()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        var entries = new List<FileEntry>
        {
            new() { FileName = "a.mp4" },
            new() { FileName = "b.mp4" },
        };
        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(new FileScanResult(entries, Array.Empty<Guid>()));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: results are surfaced and the success status is raised.
        Assert.Equal(2, vm.ScannedFiles.Count);
        Assert.True(vm.HasFiles);
        Assert.Equal("Found 2 file(s).", captured[^1]);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.Equal("/some/path", vm.CurrentFolderPath);

        await scanner.Received(1)
            .ScanFolderAsync("/some/path", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScanFolderAsync_RaisesScanFailed_AndResetsState_WhenScannerThrows()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<FileScanResult>(new InvalidOperationException("boom")));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: the failure status is raised and the busy state is reset.
        Assert.StartsWith("Scan failed:", captured[^1]);
        Assert.Empty(vm.ScannedFiles);
        Assert.False(vm.HasFiles);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
    }

    [Fact]
    public async Task ScanFolderAsync_RaisesEmptyState_WhenNoFilesFound()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>()));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: the empty-state status is raised and state is correct.
        Assert.Empty(vm.ScannedFiles);
        Assert.False(vm.HasFiles);
        Assert.Equal("Scan complete — no video files found.", captured[^1]);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.Equal("/some/path", vm.CurrentFolderPath);
    }

    [Fact]
    public async Task ScanFolderAsync_SecondInvocation_CancelsInProgressScan_NotLaunchesConcurrent()
    {
        // Arrange: the scanner stays "running" until released, letting us issue a second
        // invocation while the first scan is still in progress.
        var scanner = Substitute.For<IFileScannerService>();
        var gate = new TaskCompletionSource<FileScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(t => gate.Task);
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        // Act: start the first scan on a separate task, then issue a re-entry invocation.
        var firstScan = vm.ScanFolderAsync("/some/path");
        await Task.Delay(20); // let the first scan reach the await point
        Assert.True(vm.IsScanning);

        await vm.ScanFolderAsync("/some/path");

        // Act: release the scanner so the (cancelled) first scan can unwind.
        gate.TrySetResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>()));
        await firstScan;

        // Assert: the first scan observed cancellation and reported a cancel status; the
        // scanner was invoked exactly once (no concurrent scan was launched).
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.StartsWith("Scan cancelled.", captured[^1]);
        await scanner.Received(1)
            .ScanFolderAsync("/some/path", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScanFolderAsync_CancelScanAsync_AbortsCleanly_AndSetsStatus()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var gate = new TaskCompletionSource<FileScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(t => gate.Task);
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);
        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        var firstScan = vm.ScanFolderAsync("/some/path");
        await Task.Delay(20);
        Assert.True(vm.IsScanning);

        // Act: cancel the in-progress scan.
        await vm.CancelScanAsync();

        // Assert: busy state reset immediately; scanner still pending until released.
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.StartsWith("Scan cancelled.", captured[^1]);

        gate.TrySetResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>()));
        await firstScan;

        // Assert: the cancelled scan surfaced a cancel status and did not clobber state.
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
    }

    [Fact]
    public async Task ScanFolderAsync_CancelScanAsync_WhenIdle_IsANoop()
    {
        // Arrange
        var vm = new FolderBrowserViewModel(Substitute.For<IFileScannerService>(), NullLogger<FolderBrowserViewModel>.Instance);

        // Act
        await vm.CancelScanAsync();

        // Assert: no-op when no scan is running.
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
    }

    [Fact]
    public async Task ScanFolderAsync_CancelThenRestart_DoesNotDisposeNextScanCTS()
    {
        // Arrange: block each call so we can cancel scan A, start scan B, then release A.
        var scanner = Substitute.For<IFileScannerService>();
        var gateA = new TaskCompletionSource<FileScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateB = new TaskCompletionSource<FileScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokens = new List<CancellationToken>();
        scanner.ScanFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ctx =>
            {
                tokens.Add(ctx.Arg<CancellationToken>());
                return tokens.Count == 1 ? gateA.Task : gateB.Task;
            });
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);

        // Act: start scan A, cancel it, then start scan B, then release A so its finally runs.
        var scanA = vm.ScanFolderAsync("/some/path");
        await Task.Delay(20);
        Assert.True(vm.IsScanning);

        await vm.CancelScanAsync();

        var scanB = vm.ScanFolderAsync("/some/path");
        await Task.Delay(20);
        Assert.True(vm.IsScanning);

        // Release A: its finally runs. Without the ownership check this disposes B's CTS.
        gateA.TrySetResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>()));
        await scanA;

        // Assert: B's CTS was not disposed by A's finishing scan — the token is still alive.
        // Reading IsCancellationRequested on a disposed CTS throws ObjectDisposedException, so
        // a clean read proves B's CTS survived A's finally block.
        var bToken = tokens[1];
        Assert.False(bToken.IsCancellationRequested);

        // B is still running and the UI still reports a scan in progress.
        Assert.True(vm.IsScanning);

        // Release B and confirm a clean shutdown.
        gateB.TrySetResult(new FileScanResult(Array.Empty<FileEntry>(), Array.Empty<Guid>()));
        await scanB;
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
    }
}

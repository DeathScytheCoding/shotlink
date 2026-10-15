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
    public async Task ScanFolderAsync_SetsScanError_WhenPathIsNullOrWhitespace(string? path)
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);

        // Act (null is passed intentionally to exercise the null-input guard).
        await vm.ScanFolderAsync(path!);

        // Assert: error surfaced and the scanner was never called.
        Assert.Equal("Please enter a folder path.", vm.ScanError);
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

        var entries = new List<FileEntry>
        {
            new() { FileName = "a.mp4" },
            new() { FileName = "b.mp4" },
        };
        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FileEntry>>(entries));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: results are surfaced and state is correct.
        Assert.Equal(2, vm.ScannedFiles.Count);
        Assert.True(vm.HasFiles);
        Assert.Equal("Found 2 file(s).", vm.ScanStatus);
        Assert.Null(vm.ScanError);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.Equal("/some/path", vm.CurrentFolderPath);

        await scanner.Received(1)
            .ScanFolderAsync("/some/path", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ScanFolderAsync_SetsScanError_AndResetsState_WhenScannerThrows()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);

        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<FileEntry>>(new InvalidOperationException("boom")));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: the failure is surfaced and the busy state is reset.
        Assert.StartsWith("Scan failed:", vm.ScanError);
        Assert.Null(vm.ScanStatus);
        Assert.Empty(vm.ScannedFiles);
        Assert.False(vm.HasFiles);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
    }

    [Fact]
    public async Task ScanFolderAsync_SetsEmptyState_WhenNoFilesFound()
    {
        // Arrange
        var scanner = Substitute.For<IFileScannerService>();
        var vm = new FolderBrowserViewModel(scanner, NullLogger<FolderBrowserViewModel>.Instance);

        scanner.ScanFolderAsync("/some/path", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<FileEntry>>(new List<FileEntry>()));

        // Act
        await vm.ScanFolderAsync("/some/path");

        // Assert: the empty-state placeholder is surfaced and state is correct.
        Assert.Empty(vm.ScannedFiles);
        Assert.False(vm.HasFiles);
        Assert.Equal("Scan complete \u2014 no video files found.", vm.ScanStatus);
        Assert.Null(vm.ScanError);
        Assert.False(vm.IsScanning);
        Assert.True(vm.CanScan);
        Assert.Equal("/some/path", vm.CurrentFolderPath);
    }
}

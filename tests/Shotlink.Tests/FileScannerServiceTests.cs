using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProbeEnvironmentCollection
{
    public const string Name = "Probe environment";
}

[Collection(ProbeEnvironmentCollection.Name)]
public sealed class FileScannerServiceTests
{
    [Fact]
    public async Task SuccessfulFakeProbePersistsMetadataAndCountsMeasurement()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "success.mp4");
        await File.WriteAllTextAsync(file, "fixture");
        var fakeProbe = FakeFfprobe.CreateJson(folder.Path,
            "{\"format\":{\"duration\":\"12.5\"},\"streams\":[{\"width\":1920,\"height\":1080,\"codec_name\":\"h264\"}]}");
        using var probePath = new FfprobePath(fakeProbe);
        var scanner = new FileScannerService(database.Options,
            NullLogger<FileScannerService>.Instance, new PathResolver());

        var result = await scanner.ScanFilesAsync([file], CancellationToken.None, folder.Path,
            database.Options, ScanMode.Add);

        var entry = Assert.Single(result.NewEntries);
        Assert.Contains(entry.Id, result.MetadataMeasuredIds);
        Assert.Equal(ProbeOutcome.Succeeded, result.ProbeOutcomes[entry.Id]);
        Assert.Empty(result.StaleMetadataIds);
        Assert.Equal(1920, entry.Width);
        Assert.Equal(1080, entry.Height);
        Assert.Equal("h264", entry.Codec);
        Assert.Equal(TimeSpan.FromSeconds(12.5), entry.Duration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrMalformedFakeProbeKeepsScanUsableWithoutCountingMeasurement(bool nonZeroExit)
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "unavailable.mp4");
        await File.WriteAllTextAsync(file, "fixture");
        var fakeProbe = nonZeroExit
            ? FakeFfprobe.CreateFailing(folder.Path)
            : FakeFfprobe.CreateJson(folder.Path, "not-json");
        using var probePath = new FfprobePath(fakeProbe);
        var scanner = new FileScannerService(database.Options,
            NullLogger<FileScannerService>.Instance, new PathResolver());

        var result = await scanner.ScanFilesAsync([file], CancellationToken.None, folder.Path,
            database.Options, ScanMode.Add);

        var entry = Assert.Single(result.NewEntries);
        Assert.Equal(nonZeroExit ? ProbeOutcome.Failed : ProbeOutcome.InvalidOutput,
            result.ProbeOutcomes[entry.Id]);
        Assert.Empty(result.MetadataMeasuredIds);
        Assert.Empty(result.StaleMetadataIds);
        Assert.Null(entry.Width);
        Assert.Null(entry.Height);
        Assert.Null(entry.Duration);
        Assert.Null(entry.Codec);
    }

    [Fact]
    public async Task SlowFakeProbeTimesOutAndDoesNotHoldTheScan()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "slow.mp4");
        await File.WriteAllTextAsync(file, "fixture");
        using var probePath = new FfprobePath(FakeFfprobe.CreateSlow(folder.Path));
        var scanner = new FileScannerService(database.Options,
            NullLogger<FileScannerService>.Instance, new PathResolver(), TimeSpan.FromMilliseconds(250));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var result = await scanner.ScanFilesAsync([file], CancellationToken.None, folder.Path,
            database.Options, ScanMode.Add);

        stopwatch.Stop();
        Assert.Single(result.NewEntries);
        Assert.Equal(ProbeOutcome.TimedOut, result.ProbeOutcomes[Assert.Single(result.NewEntries).Id]);
        Assert.Empty(result.MetadataMeasuredIds);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Probe timeout took {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task CancellationTerminatesFakeProbeAndFollowingScanStillSucceeds()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var slowFile = Path.Combine(folder.Path, "cancelled.mp4");
        var successFile = Path.Combine(folder.Path, "success.mp4");
        await File.WriteAllTextAsync(slowFile, "slow fixture");
        await File.WriteAllTextAsync(successFile, "success fixture");
        var scanner = new FileScannerService(database.Options,
            NullLogger<FileScannerService>.Instance, new PathResolver());

        using (new FfprobePath(FakeFfprobe.CreateSlow(folder.Path)))
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250)))
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanFilesAsync(
                [slowFile], cancellation.Token, folder.Path, database.Options, ScanMode.Add));
        }

        using (new FfprobePath(FakeFfprobe.CreateJson(folder.Path,
                   "{\"streams\":[{\"width\":640,\"height\":360,\"codec_name\":\"h264\"}] }")))
        {
            var following = await scanner.ScanFilesAsync([successFile], CancellationToken.None,
                folder.Path, database.Options, ScanMode.Add);
            Assert.Contains(Assert.Single(following.NewEntries).Id, following.MetadataMeasuredIds);
        }
    }

    [Fact]
    public async Task ProbeOutputReaderCapsStoredCharactersAndContinuesDraining()
    {
        var oversized = new string('x', 1_048_576 + 100);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(oversized));
        using var reader = new StreamReader(stream);

        var output = await FileScannerService.ReadBoundedOutputAsync(reader, CancellationToken.None);

        Assert.Equal(1_048_576, output.Text.Length);
        Assert.True(output.WasTruncated);
    }

    [Fact]
    public async Task Refresh_ProbesMediaMovedWithProjectWithoutChangingItsIdentity()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var stored = Path.Combine(folder.Path, "old", "clip.mp4");
        var moved = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(moved, "video placeholder");
        var id = Guid.NewGuid();
        await using (var context = new ProductionContext(database.Options))
        {
            context.FileEntries.Add(new FileEntry
            {
                Id = id,
                FileName = "clip.mp4",
                FilePath = stored,
                RelativePathHint = "clip.mp4",
            });
            await context.SaveChangesAsync();
        }
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        resolver.AccessPolicy.ApproveRoot(folder.Path, folder.Path);
        var scanner = new FileScannerService(database.Options,
            NullLogger<FileScannerService>.Instance, resolver);
        using var probe = new FfprobePath(FakeFfprobe.CreateJson(folder.Path,
            """{"streams":[{"codec_name":"h264","width":640,"height":360}]}"""));

        await scanner.ScanFilesAsync([stored], CancellationToken.None, folder.Path, database.Options, ScanMode.Refresh);

        await using var verify = new ProductionContext(database.Options);
        var clip = await verify.FileEntries.SingleAsync();
        Assert.Equal(id, clip.Id);
        Assert.Equal(stored, clip.FilePath);
        Assert.Equal("clip.mp4", clip.RelativePathHint);
        Assert.Equal(640, clip.Width);
    }

    [Fact]
    public async Task FailedProbeRetainsPriorMetadataForUnchangedFileAndClearsItAfterReplacement()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var file = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(file, "unchanged video bytes");
        var timestamp = DateTime.UtcNow.AddMinutes(-2);
        File.SetLastWriteTimeUtc(file, timestamp);
        var info = new FileInfo(file);
        var clipId = Guid.NewGuid();
        await using (var context = new ProductionContext(database.Options))
        {
            context.FileEntries.Add(new FileEntry
            {
                Id = clipId,
                FileName = Path.GetFileName(file),
                FilePath = Path.GetFullPath(file),
                FileSize = info.Length,
                LastModifiedUtc = info.LastWriteTimeUtc,
                Duration = TimeSpan.FromSeconds(12),
                Width = 640,
                Height = 360,
                Codec = "h264",
            });
            await context.SaveChangesAsync();
        }

        var oldProbePath = Environment.GetEnvironmentVariable("FFPROBE_PATH");
        var oldPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            Environment.SetEnvironmentVariable("FFPROBE_PATH", null);
            Environment.SetEnvironmentVariable("PATH", folder.Path);
            var resolver = new PathResolver(new MediaPathAccessPolicy());
            resolver.AccessPolicy.ApproveRoot(folder.Path, folder.Path);
            var scanner = new FileScannerService(database.Options,
                NullLogger<FileScannerService>.Instance, resolver);

            var unchanged = await scanner.ScanFilesAsync([file], CancellationToken.None, folder.Path,
                database.Options, ScanMode.Refresh);
            Assert.Empty(unchanged.NewEntries);
            Assert.Contains(clipId, unchanged.AlreadyPresentIds);
            Assert.Contains(clipId, unchanged.StaleMetadataIds);
            Assert.Empty(unchanged.MetadataMeasuredIds);
            Assert.Equal(ProbeOutcome.Unavailable, unchanged.ProbeOutcomes[clipId]);

            await using (var check = new ProductionContext(database.Options))
            {
                var entry = await check.FileEntries.FindAsync(clipId);
                Assert.Equal(640, entry!.Width);
                Assert.Equal(360, entry.Height);
                Assert.Equal(TimeSpan.FromSeconds(12), entry.Duration);
                Assert.Equal("h264", entry.Codec);
            }

            await File.WriteAllTextAsync(file, "replacement with other bytes");
            File.SetLastWriteTimeUtc(file, timestamp.AddMinutes(1));
            var replacedResult = await scanner.ScanFilesAsync([file], CancellationToken.None, folder.Path,
                database.Options, ScanMode.Refresh);
            Assert.Empty(replacedResult.StaleMetadataIds);
            Assert.Empty(replacedResult.MetadataMeasuredIds);
            Assert.Equal(ProbeOutcome.Unavailable, replacedResult.ProbeOutcomes[clipId]);

            await using var replaced = new ProductionContext(database.Options);
            var replacement = await replaced.FileEntries.FindAsync(clipId);
            Assert.Null(replacement!.Width);
            Assert.Null(replacement.Height);
            Assert.Null(replacement.Duration);
            Assert.Null(replacement.Codec);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FFPROBE_PATH", oldProbePath);
            Environment.SetEnvironmentVariable("PATH", oldPath);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task RelinkThenFailedProbeRetainsMetadataOnlyForMatchingFingerprint(bool sizeChanged, bool timeChanged)
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var target = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(target, "fixture");
        var info = new FileInfo(target);
        var clip = new FileEntry
        {
            FileName = "clip.mp4",
            FilePath = Path.Combine(folder.Path, "old", "clip.mp4"),
            FileSize = sizeChanged ? info.Length + 1 : info.Length,
            LastModifiedUtc = timeChanged ? info.LastWriteTimeUtc.AddMinutes(-1) : info.LastWriteTimeUtc,
            Duration = TimeSpan.FromSeconds(12),
            Width = 640,
            Height = 360,
            Codec = "h264",
        };
        await using (var context = new ProductionContext(database.Options))
        {
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
        }

        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var relinker = new RelinkService(resolver);
        var relinked = await relinker.ApplyAsync(database.Options, folder.Path,
            new Dictionary<Guid, string> { [clip.Id] = target });
        Assert.Equal(clip.Id, Assert.Single(relinked));

        using var probePath = new FfprobePath(FakeFfprobe.CreateFailing(folder.Path));
        var scanner = new FileScannerService(database.Options, NullLogger<FileScannerService>.Instance, resolver);
        var result = await scanner.ScanFilesAsync([target], CancellationToken.None, folder.Path,
            database.Options, ScanMode.Refresh);

        Assert.Equal(ProbeOutcome.Failed, result.ProbeOutcomes[clip.Id]);
        var unchanged = !sizeChanged && !timeChanged;
        await using var verified = new ProductionContext(database.Options);
        var entry = await verified.FileEntries.SingleAsync();
        Assert.Equal(clip.Id, entry.Id);
        Assert.Equal(info.Length, entry.FileSize);
        Assert.Equal(info.LastWriteTimeUtc, entry.LastModifiedUtc);
        Assert.Equal(unchanged ? clip.Duration : null, entry.Duration);
        Assert.Equal(unchanged ? clip.Width : null, entry.Width);
        Assert.Equal(unchanged ? clip.Height : null, entry.Height);
        Assert.Equal(unchanged ? clip.Codec : null, entry.Codec);
    }
}

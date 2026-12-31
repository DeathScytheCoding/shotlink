using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for <see cref="TransferPaneViewModel"/>'s clip-loading behavior: it queries the linked
/// <see cref="ShotClip"/> rows for the selected shot, orders them, and wraps each <see cref="FileEntry"/>
/// in a <see cref="TransferClipViewModel"/> with pre-formatted metadata.
/// </summary>
public class TransferPaneViewModelTests
{
    private sealed class DelayedExporter : IProjectFormatExporter
    {
        public string Name => "Test";
        public string DefaultExtension => ".json";
        public bool SupportsSaveDialog => true;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Release() => _release.TrySetResult();

        public async Task<ProjectExportResult> ExportAsync(IReadOnlyList<ExportableShot> shots,
            string destinationPath, CancellationToken cancellationToken, IProgress<int>? progress = null)
        {
            Started.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return new ProjectExportResult { DestinationPath = destinationPath, ExportedCount = shots.Count };
        }
    }

    [Fact]
    public async Task OldExportCompletionDoesNotChangeNewProjectExportState()
    {
        using var firstDatabase = new TestDatabase();
        using var secondDatabase = new TestDatabase();
        var pane = CreatePane(firstDatabase.Options);
        var first = new DelayedExporter();
        var second = new DelayedExporter();
        var oldExport = pane.ExportAsync(first, "old.json", CancellationToken.None);
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        pane.DbOptions = secondDatabase.Options;
        var newExport = pane.ExportAsync(second, "new.json", CancellationToken.None);
        await second.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        first.Release();
        await oldExport;
        Assert.True(pane.IsExportInProgress);
        Assert.Empty(pane.ExportSummary);

        second.Release();
        await newExport;
        Assert.False(pane.IsExportInProgress);
        Assert.Contains("new.json", pane.ExportSummary);
        Assert.DoesNotContain("old.json", pane.ExportSummary);
    }

    private static readonly Guid ShotIdA = Guid.NewGuid();

    private static ShotItemViewModel CreateShot(Guid shotId)
        => new(new Shot { Id = shotId, Name = "Shot" }, Enumerable.Empty<LinkedClip>(), parent: null!);

    /// <summary>
    /// A single seeded clip: name, duration, width, height, codec, size, absolute path, link order.
    /// </summary>
    private readonly record struct SeedClip(
        string Name, TimeSpan? Duration, int? Width, int? Height, string? Codec, long FileSize, string Path, int Order);

    private static TransferPaneViewModel CreatePane(DbContextOptions<ProductionContext> options)
        => new(options, NullLogger<TransferPaneViewModel>.Instance, new PathResolver());

    private static void SeedShotAndClips(DbContextOptions<ProductionContext> options, Guid shotId, params SeedClip[] clips)
    {
        using var context = new ProductionContext(options);
        context.Shots.Add(new Shot { Id = shotId });
        foreach (var clip in clips)
        {
            var file = new FileEntry
            {
                Id = Guid.NewGuid(),
                FileName = clip.Name,
                FilePath = clip.Path,
                Duration = clip.Duration,
                Width = clip.Width,
                Height = clip.Height,
                Codec = clip.Codec,
                FileSize = clip.FileSize,
                LastModifiedUtc = DateTime.UtcNow,
            };
            context.FileEntries.Add(file);
            context.ShotClips.Add(new ShotClip
            {
                ShotId = shotId,
                ClipId = file.Id,
                Order = clip.Order,
            });
        }

        context.SaveChanges();
    }

    [Fact]
    public async Task TransferClipRechecksApprovalBeforeDragAccess()
    {
        using var folder = new TempFolder();
        var mediaPath = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(mediaPath, "fixture");
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        resolver.AccessPolicy.ApproveRoot(folder.Path, folder.Path);
        var entry = new FileEntry { FileName = "clip.mp4", FilePath = mediaPath };
        var clip = new TransferClipViewModel(entry, resolver.Resolve(entry, folder.Path), resolver, folder.Path);

        Assert.True(clip.IsSafeForMediaAccess);

        resolver.AccessPolicy.Clear(folder.Path);

        Assert.False(clip.IsSafeForMediaAccess);
    }

    private sealed class BlockingReaderInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Started => _started.Task;
        public void Release() => _release.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _started.TrySetResult();
            await _release.Task.WaitAsync(cancellationToken);
            return result;
        }
    }

    [Fact]
    public async Task NewProjectLoadWinsWhenPreviousProjectQueryFinishesLate()
    {
        using var oldDatabase = new TestDatabase();
        using var newDatabase = new TestDatabase();
        var oldShotId = Guid.NewGuid();
        var newShotId = Guid.NewGuid();
        SeedShotAndClips(oldDatabase.Options, oldShotId,
            new SeedClip("old.mp4", null, null, null, null, 3, "old.mp4", 0));
        SeedShotAndClips(newDatabase.Options, newShotId,
            new SeedClip("new.mp4", null, null, null, null, 3, "new.mp4", 0));

        var interceptor = new BlockingReaderInterceptor();
        var oldOptions = new DbContextOptionsBuilder<ProductionContext>(oldDatabase.Options)
            .AddInterceptors(interceptor).Options;
        var pane = CreatePane(oldOptions);
        var oldLoad = Task.Run(() => pane.LoadForSelectedShotAsync(CreateShot(oldShotId), "old-root"));
        await interceptor.Started;

        pane.DbOptions = newDatabase.Options;
        var newLoad = pane.LoadForSelectedShotAsync(CreateShot(newShotId), "new-root");
        await newLoad;
        interceptor.Release();
        await oldLoad;

        Assert.Single(pane.Clips);
        Assert.Equal("new.mp4", pane.Clips[0].FileName);
        Assert.False(pane.IsLoading);
    }

    [Fact]
    public async Task LoadForSelectedShotAsync_PopulatesClipsWithMetadata()
    {
        using var db = new TestDatabase();
        var options = db.Options;

        var clip1 = new SeedClip("Alpha.mp4", TimeSpan.FromSeconds(59), 1920, 1080, "h264", 1024, @"C:\media\alpha.mp4", 0);
        var clip2 = new SeedClip("Beta.mp4", TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(30), 1280, 720, "hevc", 2048, @"C:\media\beta.mp4", 1);
        SeedShotAndClips(options, ShotIdA, clip1, clip2);

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(CreateShot(ShotIdA), null);

        Assert.True(pane.HasClips);
        Assert.Equal(2, pane.Clips.Count);

        var first = pane.Clips[0];
        Assert.Equal(clip1.Name, first.FileName);
        Assert.Equal("00:59", first.DurationText);
        Assert.Equal("1920x1080", first.ResolutionText);
        Assert.Equal("h264", first.CodecText);
        Assert.Equal("1 KB", first.FileSizeText);

        var second = pane.Clips[1];
        Assert.Equal(clip2.Name, second.FileName);
        Assert.Equal("01:30", second.DurationText);
        Assert.Equal("1280x720", second.ResolutionText);
        Assert.Equal("hevc", second.CodecText);
        Assert.Equal("2 KB", second.FileSizeText);
    }
    [Fact]
    public async Task LoadForSelectedShotAsync_NoClips()
    {
        using var db = new TestDatabase();
        var options = db.Options;
        using var context = new ProductionContext(options);
        context.Shots.Add(new Shot { Id = ShotIdA });
        context.SaveChanges();

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(CreateShot(ShotIdA), null);

        Assert.True(pane.HasShot);
        Assert.False(pane.HasClips);
        Assert.Empty(pane.Clips);
    }

    [Fact]
    public async Task LoadForSelectedShotAsync_NullShot_ClearsPane()
    {
        using var db = new TestDatabase();
        var options = db.Options;

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(null, null);

        Assert.False(pane.HasShot);
        Assert.False(pane.HasClips);
        Assert.Empty(pane.Clips);
    }

    [Fact]
    public async Task LoadForSelectedShotAsync_OrdersByLinkOrder()
    {
        using var db = new TestDatabase();
        var options = db.Options;

        // Seed in the opposite of the requested display order: order 1 before order 0.
        SeedShotAndClips(options, ShotIdA,
            new SeedClip("Second.mp4", null, null, null, null, 0, @"C:\media\second.mp4", 1),
            new SeedClip("First.mp4", null, null, null, null, 0, @"C:\media\first.mp4", 0));

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(CreateShot(ShotIdA), null);

        Assert.Equal(2, pane.Clips.Count);
        Assert.Equal("First.mp4", pane.Clips[0].FileName);
        Assert.Equal("Second.mp4", pane.Clips[1].FileName);
    }

    [Fact]
    public async Task LoadForSelectedShotAsync_ResolvesRelativeHintUnderProjectRoot()
    {
        using var db = new TestDatabase();
        var options = db.Options;

        // A relative hint that, combined with the project root, points to an existing file.
        using var tempRoot = new TempFolder();
        var relativePath = Path.Combine("media", "clip.mp4");
        var resolvedPath = Path.GetFullPath(Path.Combine(tempRoot.Path, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(resolvedPath)!);
        File.WriteAllText(resolvedPath, "placeholder");
        new PathResolver().AccessPolicy.ApproveRoot(tempRoot.Path, tempRoot.Path);

        var shotId = ShotIdA;
        using (var context = new ProductionContext(options))
        {
            context.Shots.Add(new Shot { Id = shotId });
            var file = new FileEntry
            {
                Id = Guid.NewGuid(),
                FileName = "clip.mp4",
                FilePath = Path.Combine(tempRoot.Path, "old-location", "clip.mp4"),
                RelativePathHint = relativePath.Replace('\\', '/'),
                LastModifiedUtc = DateTime.UtcNow,
            };
            context.FileEntries.Add(file);
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = file.Id, Order = 0 });
            context.SaveChanges();
        }

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(CreateShot(shotId), tempRoot.Path);

        var clip = Assert.Single(pane.Clips);
        Assert.Equal(resolvedPath, clip.ResolvedFilePath);
        Assert.False(clip.IsMissing);
    }

    [Fact]
    public async Task LoadForSelectedShotAsync_MissingWhenNeitherPathExists()
    {
        using var db = new TestDatabase();
        var options = db.Options;

        var shotId = ShotIdA;
        using (var context = new ProductionContext(options))
        {
            context.Shots.Add(new Shot { Id = shotId });
            var file = new FileEntry
            {
                Id = Guid.NewGuid(),
                FileName = "ghost.mp4",
                FilePath = @"C:\does\not\exist\ghost.mp4",
                RelativePathHint = @"missing\ghost.mp4",
                LastModifiedUtc = DateTime.UtcNow,
            };
            context.FileEntries.Add(file);
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = file.Id, Order = 0 });
            context.SaveChanges();
        }

        var pane = CreatePane(options);
        await pane.LoadForSelectedShotAsync(CreateShot(shotId), @"C:\any\project");

        var clip = Assert.Single(pane.Clips);
        Assert.True(clip.IsMissing);
    }
}

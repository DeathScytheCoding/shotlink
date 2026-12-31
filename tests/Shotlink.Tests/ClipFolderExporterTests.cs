using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Tests.Helpers;
using System.Threading;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for <see cref="ClipFolderExporter.ExportAsync"/>, which copies each shot's linked clips
/// into a per-shot folder tree beneath a titled destination.
/// </summary>
public sealed class ClipFolderExporterTests : IDisposable
{
    private readonly string _tempDir;

    public ClipFolderExporterTests()
    {
        _tempDir = Path.Combine(Environment.CurrentDirectory, ".test-temp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        try { Directory.Delete(Path.GetDirectoryName(_tempDir)!); } catch { }
    }

    private static DbContextOptions<ProductionContext> NewOptions(string path) =>
        new DbContextOptionsBuilder<ProductionContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;

    private static ClipFolderExporter NewExporter() =>
        new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, new PathResolver());

    [Fact]
    public async Task ExportAsync_ReportsBlockedMediaAsFailedRatherThanMissing()
    {
        var (options, _, _) = SeedProject(Path.Combine(_tempDir, "blocked.shotlink"));
        var exporter = new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance,
            new PathResolver(new MediaPathAccessPolicy()));

        var result = await exporter.ExportAsync(options, Path.Combine(_tempDir, "blocked-output"), "Delivery");

        Assert.Equal(0, result.CopiedCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(4, result.ErrorsCount);
    }

    /// <summary>
    /// Seeds a project with a <c>.shotlink</c> file and a media folder holding real clip files,
    /// then returns the options, the list of expected media paths, and the id of the empty-name shot.
    /// </summary>
    private (DbContextOptions<ProductionContext> Options, List<string> ExpectedMediaPaths, Guid EmptyNameShotId) SeedProject(string path)
    {
        var mediaDir = Path.Combine(_tempDir, "media");
        mediaDir = Path.GetFullPath(mediaDir);
        Directory.CreateDirectory(mediaDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, Path.GetDirectoryName(Path.GetFullPath(path)));

        // Shot "A_01" with two clips (Order 0, 1).
        var a01ClipA = Path.Combine(mediaDir, "A_01_clipA.mp4");
        var a01ClipB = Path.Combine(mediaDir, "A_01_clipB.mp4");
        // Shot "B_02" with one clip.
        var b02Clip = Path.Combine(mediaDir, "B_02_clip.mp4");
        // Empty-name shot with one clip (tests the Guid subfolder fallback).
        var emptyShotClip = Path.Combine(mediaDir, "empty_shot_clip.mp4");

        File.WriteAllText(a01ClipA, "not real media, just bytes");
        File.WriteAllText(a01ClipB, "not real media, just bytes");
        File.WriteAllText(b02Clip, "not real media, just bytes");
        File.WriteAllText(emptyShotClip, "not real media, just bytes");

        var options = NewOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var a01 = new Shot { Name = "A_01" };
        var b02 = new Shot { Name = "B_02" };
        var emptyShot = new Shot { Name = string.Empty };
        ctx.Shots.AddRange(a01, b02, emptyShot);
        ctx.SaveChanges();

        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipA.mp4", a01ClipA).Id, Order = 0 },
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipB.mp4", a01ClipB).Id, Order = 1 },
            new ShotClip { ShotId = b02.Id, ClipId = AddFileEntry(ctx, "B_02_clip.mp4", b02Clip).Id, Order = 0 },
            new ShotClip { ShotId = emptyShot.Id, ClipId = AddFileEntry(ctx, "empty_shot_clip.mp4", emptyShotClip).Id, Order = 0 }
        );
        ctx.SaveChanges();

        var expected = new List<string> { a01ClipA, a01ClipB, b02Clip, emptyShotClip };
        return (options, expected, emptyShot.Id);
    }

    private static FileEntry AddFileEntry(ProductionContext ctx, string fileName, string absolutePath, string? relativePathHint = null)
    {
        var entry = new FileEntry
        {
            Id = Guid.NewGuid(),
            FileName = fileName,
            FilePath = Path.GetFullPath(absolutePath),
            FileSize = 10,
            LastModifiedUtc = DateTime.UtcNow,
            RelativePathHint = relativePathHint,
        };
        ctx.FileEntries.Add(entry);
        return entry;
    }

    [Fact]
    public async Task GetPlanAsync_UsesStoredSizesWithoutAccessingMediaFiles()
    {
        var projectPath = Path.Combine(_tempDir, "plan.shotlink");
        var (options, mediaPaths, _) = SeedProject(projectPath);
        foreach (var mediaPath in mediaPaths)
            File.Delete(mediaPath);

        var plan = await NewExporter().GetPlanAsync(options);

        Assert.Equal(4, plan.LinkedClipCount);
        Assert.Equal(40, plan.EstimatedBytes);
    }

    [Fact]
    public async Task ExportAsync_CopiesEveryShotClips_IntoPerShotFolders()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, expectedPaths, emptyNameShotId) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        // Every seeded clip is copied (A_01 has 2, B_02 has 1, empty-name shot has 1).
        Assert.Equal(4, result.CopiedCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(0, result.ErrorsCount);

        var exportRoot = Path.Combine(dest, "Export");
        Assert.True(Directory.Exists(exportRoot));

        // A per-shot subfolder exists for each shot.
        Assert.True(Directory.Exists(Path.Combine(exportRoot, "A_01")));
        Assert.True(Directory.Exists(Path.Combine(exportRoot, "B_02")));
        Assert.True(Directory.Exists(Path.Combine(exportRoot, emptyNameShotId.ToString())));

        // The copied files exist at the expected destination paths (same filename under each shot folder).
        var shotFolders = new Dictionary<string, string>
        {
            ["A_01_clipA.mp4"] = Path.Combine(exportRoot, "A_01", "A_01_clipA.mp4"),
            ["A_01_clipB.mp4"] = Path.Combine(exportRoot, "A_01", "A_01_clipB.mp4"),
            ["B_02_clip.mp4"] = Path.Combine(exportRoot, "B_02", "B_02_clip.mp4"),
            ["empty_shot_clip.mp4"] = Path.Combine(exportRoot, emptyNameShotId.ToString(), "empty_shot_clip.mp4"),
        };

        foreach (var (fileName, destinationPath) in shotFolders)
        {
            Assert.True(File.Exists(destinationPath), $"Expected copied file at {destinationPath}");
            // The copied file has the same name as the original clip.
            Assert.Equal(fileName, Path.GetFileName(destinationPath));
        }
    }

    [Fact]
    public async Task ExportAsync_SanitizesStoredNamesAndKeepsOutputContained()
    {
        var media = Path.Combine(_tempDir, "source.mp4");
        await File.WriteAllBytesAsync(media, [9, 8, 7]);
        var projectPath = Path.Combine(_tempDir, "project", "project.shotlink");
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir, Path.GetDirectoryName(projectPath));
        var options = NewOptions(projectPath);
        var shotId = Guid.NewGuid();
        var clipId = Guid.NewGuid();
        await using (var context = new ProductionContext(options))
        {
            await context.Database.MigrateAsync();
            context.Shots.Add(new Shot { Id = shotId, Name = "..\\outside" });
            context.FileEntries.Add(new FileEntry
            {
                Id = clipId,
                FileName = "..\\..\\escaped.mp4",
                FilePath = media,
                FileSize = 3,
                LastModifiedUtc = File.GetLastWriteTimeUtc(media),
            });
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = clipId, Order = 0 });
            await context.SaveChangesAsync();
        }

        var destination = Path.Combine(_tempDir, "delivery");
        var result = await NewExporter().ExportAsync(options, destination, "..\\deliver");

        Assert.Equal(1, result.CopiedCount);
        Assert.StartsWith(Path.GetFullPath(destination) + Path.DirectorySeparatorChar,
            result.DestinationFolder, StringComparison.OrdinalIgnoreCase);
        var delivered = Directory.EnumerateFiles(result.DestinationFolder, "*", SearchOption.AllDirectories).Single();
        Assert.Equal(".._.._escaped.mp4", Path.GetFileName(delivered));
        Assert.StartsWith(Path.GetFullPath(result.DestinationFolder) + Path.DirectorySeparatorChar,
            delivered, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(delivered));
        Assert.Equal(new byte[] { 9, 8, 7 }, await File.ReadAllBytesAsync(media));
    }

    [Fact]
    public async Task ExportAsync_SkipsMissingClips_CountsThem()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, expectedPaths, _) = SeedProject(projectPath);

        // Delete one of the seeded media files from disk to simulate missing media.
        var missingPath = expectedPaths[1]; // A_01_clipB.mp4
        File.Delete(missingPath);
        Assert.False(File.Exists(missingPath));

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        Assert.Equal(3, result.CopiedCount);
        Assert.Equal(1, result.MissingCount);

        // The missing clip's file was NOT created in its shot folder.
        var missingDestination = Path.Combine(dest, "Export", "A_01", "A_01_clipB.mp4");
        Assert.False(File.Exists(missingDestination));
    }

    [Fact]
    public async Task ExportAsync_NeverOverwritesExistingTitleFolder_AppendsSuffix()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var existingRoot = Path.Combine(dest, "Export");
        Directory.CreateDirectory(existingRoot);
        var marker = Path.Combine(existingRoot, "marker.txt");
        File.WriteAllText(marker, "pre-existing");

        var result = await NewExporter().ExportAsync(options, dest, "Export");

        // A folder of that name already exists, so a numeric suffix is appended.
        Assert.Equal(Path.Combine(dest, "Export - 1"), result.DestinationFolder);

        // The pre-existing marker file in dest/Export still exists and was not overwritten.
        Assert.True(File.Exists(marker));

        // Clips were copied into the suffixed folder, not the pre-existing one.
        Assert.True(Directory.Exists(Path.Combine(result.DestinationFolder, "A_01")));
        Assert.True(File.Exists(Path.Combine(result.DestinationFolder, "A_01", "A_01_clipA.mp4")));
        Assert.False(File.Exists(Path.Combine(existingRoot, "A_01", "A_01_clipA.mp4")));
    }

    [Fact]
    public async Task ConcurrentExportsUseSeparateTitleFolders()
    {
        var (options, expected, _) = SeedProject(Path.Combine(_tempDir, "concurrent.shotlink"));
        var destination = Path.Combine(_tempDir, "delivery");
        using var start = new Barrier(2);

        Task<ClipExportResult> ExportAsync() => Task.Run(async () =>
        {
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(10)));
            return await NewExporter().ExportAsync(options, destination, "Same title");
        });

        var results = await Task.WhenAll(ExportAsync(), ExportAsync());

        Assert.NotEqual(results[0].DestinationFolder, results[1].DestinationFolder);
        Assert.All(results, result => Assert.Equal(expected.Count, result.CopiedCount));
    }

    [Fact]
    public async Task ExportAsync_ShotWithEmptyName_UsesGuidSubfolder()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, expectedPaths, emptyNameShotId) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        // The empty-name shot produces a subfolder named exactly the shot's Guid.
        var expectedSubfolder = Path.Combine(result.DestinationFolder, emptyNameShotId.ToString());
        Assert.True(Directory.Exists(expectedSubfolder));

        // Its clip was copied there.
        var expectedClipName = Path.GetFileName(expectedPaths[3]);
        Assert.True(File.Exists(Path.Combine(expectedSubfolder, expectedClipName)));
    }

    [Fact]
    public async Task ExportAsync_ThrowsOnCancellation_WhenTokenCancelled()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var dest = Path.Combine(_tempDir, "out");
        // The token is cancelled before the export runs, so cancellation surfaces either from the
        // query pipeline (TaskCanceledException) or the explicit ThrowIfCancellationRequested call;
        // both derive from OperationCanceledException.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => NewExporter().ExportAsync(options, dest, "Export", cts.Token));
    }

    [Fact]
    public async Task ExportAsync_ResolvesClipsThatUseRelativePathHint()
    {
        // A project whose clips are stored via a RelativePathHint (relative to the .shotlink
        // file's directory), exactly like a saved project on disk. The exporter must resolve the
        // hint against the real project root, not a corrupted one.
        var projectRoot = Path.Combine(_tempDir, "My Project");
        Directory.CreateDirectory(projectRoot);
        var mediaDir = Path.Combine(projectRoot, "media");
        Directory.CreateDirectory(mediaDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, projectRoot);
        var clipA = Path.Combine(mediaDir, "A_01_clipA.mp4");
        var clipB = Path.Combine(mediaDir, "A_01_clipB.mp4");
        var clipC = Path.Combine(mediaDir, "B_02_clip.mp4");
        File.WriteAllText(clipA, "not real media, just bytes");
        File.WriteAllText(clipB, "not real media, just bytes");
        File.WriteAllText(clipC, "not real media, just bytes");

        var projectPath = Path.Combine(projectRoot, "My Project.shotlink");
        var options = NewOptions(projectPath);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var a01 = new Shot { Name = "A_01" };
        var b02 = new Shot { Name = "B_02" };
        ctx.Shots.AddRange(a01, b02);
        ctx.SaveChanges();

        // RelativePathHint is relative to the project root, NOT the media subfolder.
        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipA.mp4", Path.Combine(mediaDir, "A_01_clipA.mp4"), Path.Combine("media", "A_01_clipA.mp4")).Id, Order = 0 },
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipB.mp4", Path.Combine(mediaDir, "A_01_clipB.mp4"), Path.Combine("media", "A_01_clipB.mp4")).Id, Order = 1 },
            new ShotClip { ShotId = b02.Id, ClipId = AddFileEntry(ctx, "B_02_clip.mp4", Path.Combine(mediaDir, "B_02_clip.mp4"), Path.Combine("media", "B_02_clip.mp4")).Id, Order = 0 }
        );
        ctx.SaveChanges();

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        // All three clips resolve via their RelativePathHint against the real project root.
        Assert.Equal(3, result.CopiedCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(Path.Combine(dest, "Export"), result.DestinationFolder);
        Assert.True(File.Exists(Path.Combine(dest, "Export", "A_01", "A_01_clipA.mp4")));
        Assert.True(File.Exists(Path.Combine(dest, "Export", "A_01", "A_01_clipB.mp4")));
        Assert.True(File.Exists(Path.Combine(dest, "Export", "B_02", "B_02_clip.mp4")));
    }

    [Fact]
    public async Task ExportAsync_DoesNotDiscardClipsThatShareABasename()
    {
        // Two distinct media files that share a basename but live at different absolute paths are
        // separate FileEntry identities. Copying both into the same shot folder must not let the
        // second overwrite (and discard) the first.
        var mediaDir = Path.GetFullPath(Path.Combine(_tempDir, "media_collision"));
        Directory.CreateDirectory(mediaDir);

        var first = Path.Combine(mediaDir, "shared.mp4");
        var second = Path.Combine(mediaDir, "shared_source.mp4");
        File.WriteAllText(first, "first bytes");
        File.WriteAllText(second, "second bytes");

        var projectPath = Path.Combine(_tempDir, "collision.shotlink");
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, _tempDir);
        var options = NewOptions(projectPath);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var shot = new Shot { Name = "A_01" };
        ctx.Shots.Add(shot);
        ctx.SaveChanges();

        // Both clips link the same shot and share the basename "shared.mp4", but their stored paths
        // differ, so they are distinct identities that resolve to the same destination folder.
        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = shot.Id, ClipId = AddFileEntry(ctx, "shared.mp4", first).Id, Order = 0 },
            new ShotClip { ShotId = shot.Id, ClipId = AddFileEntry(ctx, "shared.mp4", second).Id, Order = 1 }
        );
        ctx.SaveChanges();

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        // Both clips are copied (none discarded) and exactly one needed a collision-safe name.
        Assert.Equal(2, result.CopiedCount);
        Assert.Equal(1, result.CollisionsCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(0, result.ErrorsCount);

        var shotFolder = Path.Combine(dest, "Export", "A_01");
        // The two destinations are distinct and each keeps its own source content.
        Assert.True(File.Exists(Path.Combine(shotFolder, "shared.mp4")));
        Assert.True(File.Exists(Path.Combine(shotFolder, "shared.mp4 - 1.mp4")));
        Assert.Equal("first bytes", File.ReadAllText(Path.Combine(shotFolder, "shared.mp4")));
        Assert.Equal("second bytes", File.ReadAllText(Path.Combine(shotFolder, "shared.mp4 - 1.mp4")));
    }

    [Fact]
    public async Task ExportAsync_RetriesWhenAnotherWriterCreatesDestinationAfterSelection()
    {
        var projectPath = Path.Combine(_tempDir, "race-project.shotlink");
        var (options, mediaPaths, _) = SeedProject(projectPath);
        var exportRoot = Path.Combine(_tempDir, "race-output");
        var contestedPath = Path.Combine(exportRoot, "Export", "A_01", "A_01_clipA.mp4");
        var injected = false;
        var exporter = new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, new PathResolver(), path =>
        {
            if (!injected && path.Equals(contestedPath, StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "concurrent writer bytes");
                injected = true;
            }
        });

        var result = await exporter.ExportAsync(options, exportRoot, "Export");

        Assert.True(injected);
        Assert.Equal(4, result.CopiedCount);
        Assert.Equal(1, result.CollisionsCount);
        Assert.Equal("concurrent writer bytes", await File.ReadAllTextAsync(contestedPath));
        Assert.Equal(await File.ReadAllTextAsync(mediaPaths[0]),
            await File.ReadAllTextAsync(Path.Combine(exportRoot, "Export", "A_01", "A_01_clipA.mp4 - 1.mp4")));
    }

    [Fact]
    public async Task ExportAsync_DoesNotDiscardClipsWhenShotsSanitizeToTheSameFolder()
    {
        // Two shots whose names sanitize to the same subfolder ("A:B" and "A?B" both become "A_B").
        // Their clips share a basename, so without collision handling the second copy overwrites and
        // discards the first.
        var mediaDir = Path.GetFullPath(Path.Combine(_tempDir, "media_sanitize"));
        Directory.CreateDirectory(mediaDir);

        var first = Path.Combine(mediaDir, "clip.mp4");
        var second = Path.Combine(mediaDir, "clip_source.mp4");
        File.WriteAllText(first, "first");
        File.WriteAllText(second, "second");

        var projectPath = Path.Combine(_tempDir, "sanitize.shotlink");
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, _tempDir);
        var options = NewOptions(projectPath);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var shot1 = new Shot { Name = "A:B" };
        var shot2 = new Shot { Name = "A?B" };
        ctx.Shots.AddRange(shot1, shot2);
        ctx.SaveChanges();

        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = shot1.Id, ClipId = AddFileEntry(ctx, "clip.mp4", first).Id, Order = 0 },
            new ShotClip { ShotId = shot2.Id, ClipId = AddFileEntry(ctx, "clip.mp4", second).Id, Order = 0 }
        );
        ctx.SaveChanges();

        var dest = Path.Combine(_tempDir, "out");
        var result = await NewExporter().ExportAsync(options, dest, "Export");

        Assert.Equal(2, result.CopiedCount);
        Assert.Equal(1, result.CollisionsCount);

        // Both shots collapsed into one sanitized subfolder, and both clips survived there.
        var shotFolder = Path.Combine(dest, "Export", "A_B");
        Assert.True(Directory.Exists(shotFolder));
        Assert.True(File.Exists(Path.Combine(shotFolder, "clip.mp4")));
        Assert.True(File.Exists(Path.Combine(shotFolder, "clip.mp4 - 1.mp4")));

        // Neither clip was discarded: the two surviving files hold both source contents. The base
        // name legitimately goes to whichever shot the (now deterministic) ordering processes first,
        // so assert the pair of contents rather than hardcoding which one wins — that assignment is
        // an implementation detail of collision naming, not the invariant under test.
        var baseFile = Path.Combine(shotFolder, "clip.mp4");
        var collisionFile = Path.Combine(shotFolder, "clip.mp4 - 1.mp4");
        var contents = new HashSet<string>
        {
            File.ReadAllText(baseFile),
            File.ReadAllText(collisionFile),
        };
        Assert.Equal(new HashSet<string> { "first", "second" }, contents);
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        private readonly List<int> _values;

        public RecordingProgress(List<int> values) => _values = values;

        public void Report(int value) => _values.Add(value);
    }

    private sealed class CallbackProgress(Action<int> callback) : IProgress<int>
    {
        public void Report(int value) => callback(value);
    }

    [Fact]
    public async Task ExportAsync_CancellationReturnsAccuratePartialResultAndKeepsCompletedFiles()
    {
        var projectPath = Path.Combine(_tempDir, "cancel-project.shotlink");
        var (options, _, _) = SeedProject(projectPath);
        using var cts = new CancellationTokenSource();
        var progress = new CallbackProgress(percent =>
        {
            if (percent >= 25)
                cts.Cancel();
        });

        var exception = await Assert.ThrowsAsync<ClipExportCanceledException>(() =>
            NewExporter().ExportAsync(options, Path.Combine(_tempDir, "cancel-output"), "Export",
                cts.Token, progress));

        var result = exception.PartialResult;
        Assert.True(result.IsCancelled);
        Assert.Equal(1, result.CopiedCount);
        Assert.Equal(3, result.CancelledCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(0, result.ErrorsCount);
        var completedFiles = Directory.GetFiles(result.DestinationFolder, "*", SearchOption.AllDirectories);
        Assert.Single(completedFiles);
        Assert.Equal("not real media, just bytes", await File.ReadAllTextAsync(completedFiles[0]));
    }

    [Fact]
    public async Task ExportAsync_ReportsProgressToCompletion()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out");
        var reported = new List<int>();
        var progress = new RecordingProgress(reported);

        var result = await NewExporter().ExportAsync(
            options, dest, "Export", CancellationToken.None, progress);

        // Every seeded clip copied, and progress advanced from 0% to 100%.
        Assert.Equal(4, result.CopiedCount);
        Assert.Equal(0, reported.Min());
        Assert.Equal(100, reported.Max());
        Assert.Contains(100, reported);
    }
}

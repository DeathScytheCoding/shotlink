using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for the <c>.shotlink</c> project-file format and Save As behaviour:
/// manifest stamping, format-version validation, path portability, and the
/// relative-hint resolution order.
/// </summary>
public sealed class ProjectExporterTests : IDisposable
{
    private readonly string _tempDir;

    public ProjectExporterTests()
    {
        var childRoot = Environment.GetEnvironmentVariable("SHOTLINK_TEST_INTERRUPTED_SAVE_ROOT");
        _tempDir = string.IsNullOrEmpty(childRoot)
            ? Path.Combine(Environment.CurrentDirectory, ".test-temp", Guid.NewGuid().ToString("N"))
            : Path.Combine(childRoot, "child-fixture");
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

    private static ProjectExporter NewExporter() =>
        new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver());

    private static (Guid ProjectId, string MediaPath) SeedProject(string path, out string mediaDir)
    {
        mediaDir = Path.Combine(Path.GetFullPath(path), "..", "media", Guid.NewGuid().ToString("N"));
        mediaDir = Path.GetFullPath(mediaDir);
        Directory.CreateDirectory(mediaDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, Path.GetDirectoryName(Path.GetFullPath(path)));

        var mediaPath = Path.Combine(mediaDir, "clip.mp4");
        File.WriteAllText(mediaPath, "not real media, just bytes");

        var options = NewOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var projectId = Guid.NewGuid();
        ctx.FileEntries.Add(new FileEntry { Id = Guid.NewGuid(), FilePath = mediaPath });
        ctx.Shots.Add(new Shot { Id = projectId, Name = "Seed" });
        ctx.SaveChanges();

        return (projectId, mediaPath);
    }

    [Fact]
    public async Task SaveAs_WritesManifestWithStableProjectId()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        var (projectId, _) = SeedProject(original, out _);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        NewExporter().CopyAndStamp(original, copy, projectId, "Copy");

        // The copy carries a manifest that mirrors the project's stable id.
        using var ctx = new ProductionContext(NewOptions(copy));
        var manifest = await ctx.ProjectManifests.FirstAsync();
        Assert.Equal(projectId, manifest.ProjectId);
        Assert.Equal("Copy", manifest.Name);
        Assert.Equal(ShotlinkProjectManifest.CurrentFormatVersion, manifest.FormatVersion);
        Assert.True(File.Exists(manifest.SourcePathHint!));
    }

    [Fact]
    public async Task Copy_RepointsRelativeHintsToNewRoot()
    {
        // Seed a project whose media lives inside its own media folder.
        var projectRoot = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(projectRoot);
        var mediaDir = Path.Combine(projectRoot, "media");
        Directory.CreateDirectory(mediaDir);
        var mediaPath = Path.Combine(mediaDir, "clip.mp4");
        File.WriteAllText(mediaPath, "bytes");

        var original = Path.Combine(projectRoot, "Original.shotlink");
        var options = NewOptions(original);
        using (var ctx = new ProductionContext(options))
        {
            ctx.Database.Migrate();
            ctx.FileEntries.Add(new FileEntry
            {
                Id = Guid.NewGuid(),
                FilePath = mediaPath,
                RelativePathHint = "media/clip.mp4",
            });
            ctx.Shots.Add(new Shot { Id = Guid.NewGuid(), Name = "Seed" });
            await ctx.SaveChangesAsync();
        }

        // Move the entire project (including the media folder) to a new root.
        var movedRoot = Path.Combine(_tempDir, "moved", "project");
        Directory.CreateDirectory(Path.GetDirectoryName(movedRoot)!);
        Directory.Move(projectRoot, movedRoot);
        MediaPathAccessPolicy.Shared.ApproveRoot(Path.Combine(movedRoot, "media"), movedRoot);
        var movedOriginal = Path.Combine(movedRoot, "Original.shotlink");

        var copy = Path.Combine(movedRoot, "New.shotlink");
        NewExporter().CopyAndStamp(movedOriginal, copy, Guid.NewGuid(), "New");

        using var copyCtx = new ProductionContext(NewOptions(copy));
        var entry = await copyCtx.FileEntries.FirstAsync();
        var resolver = new PathResolver();

        // The relative hint is stored relative to the new root and resolves to the moved media.
        Assert.Equal("media/clip.mp4", entry.RelativePathHint);
        var resolved = resolver.Resolve(entry, Path.GetDirectoryName(copy));
        Assert.True(resolved.Exists);
        Assert.Equal(Path.Combine(movedRoot, "media", "clip.mp4"), Path.GetFullPath(resolved.ResolvedPath));
    }

    [Fact]
    public async Task Copy_LeavesOriginalUntouched()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        SeedProject(original, out _);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        NewExporter().CopyAndStamp(original, copy, Guid.NewGuid(), "Copy");

        Assert.True(File.Exists(original));

        // The original file was seeded without a manifest and must remain untouched by the copy.
        using var ctx = new ProductionContext(NewOptions(original));
        var originalManifest = await ctx.ProjectManifests.FirstOrDefaultAsync();
        Assert.Null(originalManifest);
        Assert.Equal(1, await ctx.Shots.CountAsync());
    }

    [Fact]
    public async Task Copy_IsIdempotentWhenDestinationExists()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        SeedProject(original, out _);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        var exporter = NewExporter();
        exporter.CopyAndStamp(original, copy, Guid.NewGuid(), "Copy");
        Assert.True(File.Exists(copy));
        var unrelatedBackup = copy + ".old";
        File.WriteAllText(unrelatedBackup, "leave me");

        // Copying again to the same destination must not throw and must leave a valid store.
        exporter.CopyAndStamp(original, copy, Guid.NewGuid(), "Copy2");
        Assert.True(File.Exists(copy));
        Assert.Equal("leave me", File.ReadAllText(unrelatedBackup));
        Assert.Empty(Directory.EnumerateFiles(_tempDir, "Copy.shotlink.backup-*"));

        using var ctx = new ProductionContext(NewOptions(copy));
        var manifest = await ctx.ProjectManifests.FirstAsync();
        Assert.Equal("Copy2", manifest.Name);
    }

    [Fact]
    public async Task FailedPromotionAndRestore_RetainPreviousProjectAtRecoveryPath()
    {
        var source = Path.Combine(_tempDir, "source.shotlink");
        SeedProject(source, out _);
        var destination = Path.Combine(_tempDir, "destination.shotlink");
        var (oldProjectId, _) = SeedProject(destination, out _);
        await using (var old = new ProductionContext(NewOptions(destination)))
        {
            old.Shots.Add(new Shot { Name = "Previous destination" });
            await old.SaveChangesAsync();
        }

        var operations = new FailPromotionAndRestoreOperations(destination);
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(), operations);

        Assert.False(exporter.CopyAndStamp(source, destination, Guid.NewGuid(), "Replacement"));
        Assert.NotNull(exporter.RecoveryPath);
        Assert.True(File.Exists(exporter.RecoveryPath));
        Assert.False(File.Exists(destination));

        await using var recovered = new ProductionContext(NewOptions(exporter.RecoveryPath!));
        Assert.Equal(2, await recovered.Shots.CountAsync());
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Name == "Previous destination");
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Id == oldProjectId);
    }

    [Fact]
    public async Task CopyAndStamp_LockedDestinationLeavesPreviousProjectIntact()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var source = Path.Combine(_tempDir, "locked-source.shotlink");
        SeedProject(source, out _);
        var destination = Path.Combine(_tempDir, "locked-destination.shotlink");
        var (oldProjectId, _) = SeedProject(destination, out _);
        await using (var old = new ProductionContext(NewOptions(destination)))
        {
            old.Shots.Add(new Shot { Name = "Locked destination remains" });
            await old.SaveChangesAsync();
        }

        var exporter = NewExporter();
        using (new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(exporter.CopyAndStamp(source, destination, Guid.NewGuid(), "Replacement"));
        }

        Assert.True(File.Exists(destination));
        await using var recovered = new ProductionContext(NewOptions(destination));
        Assert.Equal(2, await recovered.Shots.CountAsync());
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Name == "Locked destination remains");
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Id == oldProjectId);
        Assert.Empty(Directory.EnumerateFiles(_tempDir, ".shotlink-temp-*.shotlink"));
    }

    [Fact]
    public async Task CopyAndStamp_ConcurrentCallsOnSameExporterAreSerialized()
    {
        var firstSource = Path.Combine(_tempDir, "concurrent-first-source.shotlink");
        var (firstProjectId, _) = SeedProject(firstSource, out _);
        var secondSource = Path.Combine(_tempDir, "concurrent-second-source.shotlink");
        var (secondProjectId, _) = SeedProject(secondSource, out _);
        var destination = Path.Combine(_tempDir, "concurrent-destination.shotlink");
        SeedProject(destination, out _);

        using var firstStageEntered = new ManualResetEventSlim();
        using var releaseFirstStage = new ManualResetEventSlim();
        using var secondStageEntered = new ManualResetEventSlim();
        var stageCount = 0;
        var activeStages = 0;
        var maximumActiveStages = 0;
        var firstCopyId = Guid.NewGuid();
        var secondCopyId = Guid.NewGuid();
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
            PhysicalProjectFileOperations.Instance,
            stage =>
            {
                if (stage != "snapshot")
                    return;

                var active = Interlocked.Increment(ref activeStages);
                int observed;
                while (active > (observed = Volatile.Read(ref maximumActiveStages))
                       && Interlocked.CompareExchange(ref maximumActiveStages, active, observed) != observed)
                {
                }

                if (Interlocked.Increment(ref stageCount) == 1)
                {
                    firstStageEntered.Set();
                    if (!releaseFirstStage.Wait(TimeSpan.FromSeconds(10)))
                        throw new TimeoutException("Timed out waiting to release the first concurrent snapshot.");
                }
                else
                {
                    secondStageEntered.Set();
                }

                Interlocked.Decrement(ref activeStages);
            });

        var first = Task.Factory.StartNew(
            () => exporter.CopyAndStamp(firstSource, destination, firstCopyId, "First"),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(firstStageEntered.Wait(TimeSpan.FromSeconds(5)));

        using var secondCallStarted = new ManualResetEventSlim();
        var second = Task.Factory.StartNew(
            () =>
            {
                secondCallStarted.Set();
                return exporter.CopyAndStamp(secondSource, destination, secondCopyId, "Second");
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        Assert.True(secondCallStarted.Wait(TimeSpan.FromSeconds(5)));

        try
        {
            Assert.False(secondStageEntered.Wait(TimeSpan.FromMilliseconds(250)));
        }
        finally
        {
            releaseFirstStage.Set();
        }

        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal(1, maximumActiveStages);
        Assert.Empty(Directory.EnumerateFiles(_tempDir, ".shotlink-temp-*.shotlink"));
        Assert.Empty(Directory.EnumerateFiles(_tempDir, "concurrent-destination.shotlink.backup-*"));

        await using var final = new ProductionContext(NewOptions(destination));
        var manifest = await final.ProjectManifests.SingleAsync();
        Assert.Contains(manifest.Name, new[] { "First", "Second" });
        Assert.Contains(manifest.ProjectId, new[] { firstCopyId, secondCopyId });
        Assert.Equal(1, await final.Shots.CountAsync());
    }

    [Theory]
    [InlineData("snapshot")]
    [InlineData("validation")]
    public async Task CopyAndStamp_StageFailureLeavesPreviousDestinationIntact(string failedStage)
    {
        var source = Path.Combine(_tempDir, "stage-source.shotlink");
        SeedProject(source, out _);
        var destination = Path.Combine(_tempDir, "stage-destination.shotlink");
        var (oldProjectId, _) = SeedProject(destination, out _);
        await using (var old = new ProductionContext(NewOptions(destination)))
        {
            old.Shots.Add(new Shot { Name = "Old destination survives" });
            await old.SaveChangesAsync();
        }

        var previousBytes = await File.ReadAllBytesAsync(destination);
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
            PhysicalProjectFileOperations.Instance,
            stage =>
            {
                if (stage == failedStage)
                    throw new IOException($"Injected {stage} failure.");
            });

        Assert.False(exporter.CopyAndStamp(source, destination, Guid.NewGuid(), "Replacement"));
        Assert.True(File.Exists(destination));
        Assert.Equal(previousBytes, await File.ReadAllBytesAsync(destination));
        await using var recovered = new ProductionContext(NewOptions(destination));
        Assert.Equal(2, await recovered.Shots.CountAsync());
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Name == "Old destination survives");
        Assert.Contains(await recovered.Shots.ToListAsync(), shot => shot.Id == oldProjectId);
        Assert.Empty(Directory.EnumerateFiles(_tempDir, ".shotlink-temp-*.shotlink"));
    }

    [Fact]
    public void CopyAndStamp_CancelBeforePromotionPreservesDestinationAndRevokesTemporaryGrants()
    {
        var source = Path.Combine(_tempDir, "cancel-source.shotlink");
        var (projectId, media) = SeedProject(source, out _);
        var destinationRoot = Path.Combine(_tempDir, "cancel-destination");
        Directory.CreateDirectory(destinationRoot);
        var destination = Path.Combine(destinationRoot, "existing.shotlink");
        File.WriteAllText(destination, "previous destination");
        var policy = new MediaPathAccessPolicy();
        policy.ApproveFile(media, _tempDir);
        using var cancellation = new CancellationTokenSource();
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(policy),
            PhysicalProjectFileOperations.Instance, stage =>
            {
                if (stage == "validation") cancellation.Cancel();
            });

        Assert.ThrowsAny<OperationCanceledException>(() =>
            exporter.CopyAndStamp(source, destination, projectId, "Copy", cancellation.Token));
        Assert.Equal("previous destination", File.ReadAllText(destination));
        Assert.False(policy.IsApproved(media, destinationRoot));
        Assert.True(policy.IsApproved(media, _tempDir));
        Assert.Empty(Directory.EnumerateFiles(destinationRoot, ".shotlink-temp-*.shotlink"));
    }

    [Fact]
    public async Task UpgradeProject_MigrationFailureLeavesOriginalByteIdentical()
    {
        var path = Path.Combine(_tempDir, "legacy-migration-failure.shotlink");
        var (projectId, _) = SeedProject(path, out _);
        NewExporter().StampManifest(path, projectId, "Legacy");
        await using (var context = new ProductionContext(NewOptions(path)))
        {
            var manifest = await context.ProjectManifests.SingleAsync();
            manifest.FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion - 1;
            await context.SaveChangesAsync();
        }

        var originalBytes = await File.ReadAllBytesAsync(path);
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
            PhysicalProjectFileOperations.Instance,
            stage =>
            {
                if (stage == "migration")
                    throw new InvalidOperationException("Injected migration failure.");
            });

        Assert.False(exporter.UpgradeProject(path, projectId, "Legacy"));

        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.EnumerateFiles(_tempDir, ".shotlink-temp-*.shotlink"));
    }

    [Fact]
    public async Task CopyAndStamp_InterruptedProcessLeavesPreviousProjectReadable()
    {
        const string childRootVariable = "SHOTLINK_TEST_INTERRUPTED_SAVE_ROOT";
        var childRoot = Environment.GetEnvironmentVariable(childRootVariable);
        if (!string.IsNullOrEmpty(childRoot))
        {
            var childExporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
                PhysicalProjectFileOperations.Instance, stage =>
                {
                    if (stage != "validation") return;
                    File.WriteAllText(Path.Combine(childRoot, "ready"), "staged");
                    Thread.Sleep(Timeout.Infinite);
                });
            childExporter.CopyAndStamp(Path.Combine(childRoot, "source.shotlink"),
                Path.Combine(childRoot, "destination.shotlink"), Guid.NewGuid(), "Replacement");
            throw new InvalidOperationException("The interruption test process should have been stopped.");
        }

        using var folder = new TempFolder();
        var source = Path.Combine(folder.Path, "source.shotlink");
        var destination = Path.Combine(folder.Path, "destination.shotlink");
        SeedProject(source, out _);
        var (previousId, _) = SeedProject(destination, out _);
        var previousBytes = await File.ReadAllBytesAsync(destination);
        var start = new System.Diagnostics.ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add("vstest");
        start.ArgumentList.Add(typeof(ProjectExporterTests).Assembly.Location);
        start.ArgumentList.Add("--TestCaseFilter:FullyQualifiedName~CopyAndStamp_InterruptedProcessLeavesPreviousProjectReadable");
        start.Environment[childRootVariable] = folder.Path;
        using var process = System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException("Could not start the interruption test process.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            var marker = Path.Combine(folder.Path, "ready");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            while (!File.Exists(marker) && !process.HasExited)
                await Task.Delay(100, timeout.Token);
            Assert.True(File.Exists(marker), "The child exited before reaching staged validation.");
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            await Task.WhenAll(stdout, stderr).WaitAsync(TimeSpan.FromSeconds(15));
        }

        Assert.Equal(previousBytes, await File.ReadAllBytesAsync(destination));
        await using var recovered = new ProductionContext(NewOptions(destination));
        Assert.True(await recovered.Shots.AnyAsync(shot => shot.Id == previousId));
    }

    [Fact]
    public async Task CopyAndStamp_AtomicReplacementFailureLeavesDestinationInPlace()
    {
        var source = Path.Combine(_tempDir, "atomic-source.shotlink");
        var destination = Path.Combine(_tempDir, "atomic-destination.shotlink");
        SeedProject(source, out _);
        var (previousId, _) = SeedProject(destination, out _);
        var previous = await File.ReadAllBytesAsync(destination);
        var operations = new FailAtomicReplacementOperations();
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(), operations);

        Assert.False(exporter.CopyAndStamp(source, destination, Guid.NewGuid(), "Replacement"));
        Assert.True(operations.ReplaceAttempted);
        Assert.False(operations.MoveAttempted);
        Assert.Equal(previous, await File.ReadAllBytesAsync(destination));
        await using var recovered = new ProductionContext(NewOptions(destination));
        Assert.True(await recovered.Shots.AnyAsync(shot => shot.Id == previousId));
    }

    private sealed class FailAtomicReplacementOperations : IProjectFileOperations
    {
        public bool SupportsAtomicReplacement => true;
        public bool ReplaceAttempted { get; private set; }
        public bool MoveAttempted { get; private set; }
        public bool Exists(string path) => File.Exists(path);
        public void Move(string sourcePath, string destinationPath, bool overwrite)
        {
            MoveAttempted = true;
            File.Move(sourcePath, destinationPath, overwrite);
        }
        public void Replace(string sourcePath, string destinationPath, string backupPath)
        {
            ReplaceAttempted = true;
            throw new IOException("Injected atomic replacement failure.");
        }
        public void Delete(string path) => File.Delete(path);
    }

    [Fact]
    public async Task SaveAs_BackupCleanupFailureReportsRetainedPreviousDestination()
    {
        var destination = Path.Combine(_tempDir, "cleanup-destination.shotlink");
        SeedProject(destination, out _);
        var previous = await File.ReadAllBytesAsync(destination);
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
            new FailBackupCleanupOperations());
        var recent = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(_tempDir, "cleanup-recent.json"));
        var service = new ProjectService(recent, NullLogger<ProjectService>.Instance, exporter, new PathResolver());
        var created = await service.CreateAsync("Cleanup source", _tempDir);
        Assert.True(created.Success, created.Message);

        var result = await service.SaveAsAsync(destination);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(exporter.RecoveryPath);
        Assert.Contains(exporter.RecoveryPath!, result.Message);
        Assert.Equal(previous, await File.ReadAllBytesAsync(exporter.RecoveryPath!));
        Assert.Equal(destination, service.ActiveProject!.ProjectPath);
        await service.CloseAsync();
    }

    private sealed class FailBackupCleanupOperations : IProjectFileOperations
    {
        public bool Exists(string path) => File.Exists(path);
        public void Move(string sourcePath, string destinationPath, bool overwrite) =>
            File.Move(sourcePath, destinationPath, overwrite);
        public void Delete(string path) => throw new IOException("Injected backup cleanup failure.");
    }

    private sealed class FailPromotionAndRestoreOperations(string targetPath) : IProjectFileOperations
    {
        public bool Exists(string path) => File.Exists(path);

        public void Move(string sourcePath, string destinationPath, bool overwrite)
        {
            var isPromotion = sourcePath.Contains(".shotlink-temp-", StringComparison.Ordinal);
            var isRestore = sourcePath.StartsWith(targetPath + ".backup-", StringComparison.Ordinal);
            if (Path.GetFullPath(destinationPath) == Path.GetFullPath(targetPath) && (isPromotion || isRestore))
                throw new IOException("Injected promotion/restore failure.");

            File.Move(sourcePath, destinationPath, overwrite);
        }

        public void Delete(string path) => File.Delete(path);
    }

    [Fact]
    public void CopyAndStamp_CompetingDestinationPreservesBothFiles()
    {
        var source = Path.Combine(_tempDir, "race-source.shotlink");
        SeedProject(source, out _);
        var destination = Path.Combine(_tempDir, "race-destination.shotlink");
        SeedProject(destination, out _);
        var previous = File.ReadAllBytes(destination);
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver(),
            new CompetingDestinationOperations(destination));

        Assert.False(exporter.CopyAndStamp(source, destination, Guid.NewGuid(), "Replacement"));
        Assert.Equal("competing writer", File.ReadAllText(destination));
        Assert.NotNull(exporter.RecoveryPath);
        Assert.Equal(previous, File.ReadAllBytes(exporter.RecoveryPath!));
    }

    private sealed class CompetingDestinationOperations(string targetPath) : IProjectFileOperations
    {
        public bool Exists(string path) => File.Exists(path);

        public void Move(string sourcePath, string destinationPath, bool overwrite)
        {
            if (sourcePath.Contains(".shotlink-temp-", StringComparison.Ordinal) && destinationPath == targetPath)
                File.WriteAllText(targetPath, "competing writer");
            File.Move(sourcePath, destinationPath, overwrite);
        }

        public void Delete(string path) => File.Delete(path);
    }

    [Fact]
    public void ValidateFormatVersion_RejectsFutureVersion()
    {
        var path = Path.Combine(_tempDir, "Future.shotlink");
        var options = NewOptions(path);

        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.ProjectManifests.Add(new ShotlinkProjectManifest
        {
            ProjectId = Guid.NewGuid(),
            Name = "Future",
            FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion + 1,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
        });
        ctx.SaveChanges();

        Assert.Throws<InvalidDataException>(() => NewExporter().ValidateFormatVersion(path));
    }

    [Fact]
    public async Task RuntimeSqliteEngineMeetsPatchedNativeVersionFloor()
    {
        var path = Path.Combine(_tempDir, "SqliteVersion.shotlink");
        await using var context = new ProductionContext(NewOptions(path));
        await context.Database.MigrateAsync();
        var connection = context.Database.GetDbConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sqlite_version();";
        var actual = Version.Parse((string)(await command.ExecuteScalarAsync())!);

        Assert.True(actual >= new Version(3, 55, 0), $"SQLite engine {actual} is below the patched 3.55.0 floor.");
    }

    [Fact]
    public void ValidateFormatVersion_RejectsMultipleManifests()
    {
        var path = Path.Combine(_tempDir, "DuplicateManifest.shotlink");
        var options = NewOptions(path);

        using (var context = new ProductionContext(options))
        {
            context.Database.Migrate();
            context.ProjectManifests.AddRange(
                NewManifest(Guid.NewGuid(), "First"),
                NewManifest(Guid.NewGuid(), "Second"));
            context.SaveChanges();
        }

        Assert.Throws<InvalidDataException>(() => NewExporter().ValidateFormatVersion(path));
    }

    [Fact]
    public void ValidateFormatVersion_RejectsManifestWithMissingRequiredFields()
    {
        var path = Path.Combine(_tempDir, "IncompleteManifest.shotlink");
        var options = NewOptions(path);

        using (var context = new ProductionContext(options))
        {
            context.Database.Migrate();
            context.ProjectManifests.Add(NewManifest(Guid.Empty, " "));
            context.SaveChanges();
        }

        Assert.Throws<InvalidDataException>(() => NewExporter().ValidateFormatVersion(path));
    }

    private static ShotlinkProjectManifest NewManifest(Guid id, string name) => new()
    {
        ProjectId = id,
        Name = name,
        FormatVersion = ShotlinkProjectManifest.CurrentFormatVersion,
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow,
    };

    [Fact]
    public void ValidateFormatVersion_AllowsMissingManifest()
    {
        var path = Path.Combine(_tempDir, "Legacy.shotlink");
        var options = NewOptions(path);

        // A legacy store: schema + migration history, but no manifest row.
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.Shots.Add(new Shot { Name = "Legacy" });
        ctx.SaveChanges();

        // Must not throw: the absence of a manifest is a valid (legacy) store.
        NewExporter().ValidateFormatVersion(path);
    }

    [Fact]
    public void DetectLegacyProject_TreatsMissingManifestAsLegacy()
    {
        var path = Path.Combine(_tempDir, "Legacy.shotlink");
        var options = NewOptions(path);

        // A legacy store: schema + migration history, but no manifest row (pre-migration era).
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.Shots.Add(new Shot { Name = "Legacy" });
        ctx.SaveChanges();

        Assert.True(NewExporter().DetectLegacyProject(path));
    }

    [Fact]
    public async Task DetectLegacyProject_FreshStoreIsNotLegacy()
    {
        // CreateAsync stamps a manifest with the current format version, so the store is not legacy.
        var svc = new ProjectService(
            new RecentProjectStore(
                NullLogger<RecentProjectStore>.Instance,
                Path.Combine(_tempDir, "recent-projects.json")),
            NullLogger<ProjectService>.Instance,
            new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver()),
            new PathResolver());

        var created = await svc.CreateAsync("Fresh", _tempDir);
        Assert.True(created.Success);
        var path = created.Session!.ProjectPath!;

        // A store stamped by this app carries the current format version and is not a legacy store.
        Assert.False(NewExporter().DetectLegacyProject(path));

        // And its manifest really does declare the current format version.
        using var ctx2 = new ProductionContext(NewOptions(path));
        var manifest = await ctx2.ProjectManifests.FirstAsync();
        Assert.Equal(ShotlinkProjectManifest.CurrentFormatVersion, manifest.FormatVersion);
    }

    [Fact]
    public void DetectLegacyProject_OlderFormatVersionIsLegacy()
    {
        var path = Path.Combine(_tempDir, "OldFormat.shotlink");
        var options = NewOptions(path);

        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.ProjectManifests.Add(new ShotlinkProjectManifest
        {
            ProjectId = Guid.NewGuid(),
            Name = "OldFormat",
            // A manifest from a previous format version is what the D14 flow keys off.
            FormatVersion = 0,
            CreatedUtc = DateTime.UtcNow,
            UpdatedUtc = DateTime.UtcNow,
        });
        ctx.SaveChanges();

        Assert.True(NewExporter().DetectLegacyProject(path));
    }

    [Fact]
    public void Copy_ProducesByteValidSQLiteStore()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        SeedProject(original, out _);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        NewExporter().Copy(original, copy);

        // The copy is a well-formed SQLite file that opens and holds the original rows.
        using var conn = new SqliteConnection($"Data Source={copy}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Shots";
        var count = Convert.ToInt32(cmd.ExecuteScalar());
        Assert.Equal(1, count);
    }
}

/// <summary>
/// Tests for the relative-hint resolution order used by <see cref="PathResolver"/>.
/// </summary>
public sealed class PathResolverTests : IDisposable
{
    private readonly string _tempDir;

    public PathResolverTests()
    {
        _tempDir = Directory.CreateTempSubdirectory().FullName;
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static PathResolver MakeResolver() => new(new MediaPathAccessPolicy());

    private static FileEntry Entry(string? relativeHint = null, string? absolute = null) =>
        new() { RelativePathHint = relativeHint, FilePath = absolute ?? string.Empty };

    [Fact]
    public void Resolve_PrefersRelativeHintOverAbsolutePath()
    {
        var root = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(root);
        var media = Path.Combine(root, "media", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(media)!);
        File.WriteAllText(media, "x");

        var entry = Entry(relativeHint: "media/clip.mp4", absolute: Path.Combine(_tempDir, "elsewhere.mp4"));
        var resolver = MakeResolver();
        resolver.AccessPolicy.ApproveRoot(root, root);
        resolver.AccessPolicy.ApproveRoot(_tempDir, root);
        var resolved = resolver.Resolve(entry, root);

        Assert.True(resolved.Exists);
        Assert.Equal(media, Path.GetFullPath(resolved.ResolvedPath));
    }

    [Fact]
    public void Resolve_FallsBackToAbsolutePathWhenNoHint()
    {
        var media = Path.Combine(_tempDir, "clip.mp4");
        File.WriteAllText(media, "x");

        var entry = Entry(absolute: media);
        var resolver = MakeResolver();
        resolver.AccessPolicy.ApproveRoot(_tempDir, _tempDir);
        var resolved = resolver.Resolve(entry, _tempDir);

        Assert.True(resolved.Exists);
        Assert.Equal(media, Path.GetFullPath(resolved.ResolvedPath));
    }

    [Fact]
    public void Resolve_UsesAvailableOriginalWhenRelativeHintIsStale()
    {
        var original = Path.Combine(_tempDir, "source", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(original, "original");
        var movedRoot = Path.Combine(_tempDir, "moved");
        Directory.CreateDirectory(movedRoot);
        var entry = new FileEntry
        {
            FilePath = original,
            RelativePathHint = "media/clip.mp4",
        };

        var resolver = MakeResolver();
        resolver.AccessPolicy.ApproveRoot(Path.GetDirectoryName(original)!, movedRoot);
        resolver.AccessPolicy.ApproveRoot(movedRoot, movedRoot);
        var resolved = resolver.Resolve(entry, movedRoot);

        Assert.True(resolved.Exists);
        Assert.Equal(original, resolved.ResolvedPath);
    }

    [Fact]
    public void Resolve_DoesNotInspectUnapprovedExistingMedia()
    {
        var media = Path.Combine(_tempDir, "private", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(media)!);
        File.WriteAllText(media, "x");
        var resolver = MakeResolver();

        var resolved = resolver.Resolve(Entry(absolute: media), _tempDir);

        Assert.False(resolved.Exists);
        Assert.True(resolved.IsAccessBlocked);
        Assert.Equal(media, resolved.ResolvedPath);
    }

    [Fact]
    public void Resolve_RecordingFileSystemSeesNoUnapprovedMediaAccess()
    {
        var media = Path.Combine(_tempDir, "private", "clip.mp4");
        var fileSystem = new RecordingMediaFileSystem();
        var resolver = new PathResolver(new MediaPathAccessPolicy(), fileSystem);

        var resolved = resolver.Resolve(Entry(absolute: media), _tempDir);

        Assert.False(resolved.Exists);
        Assert.True(resolved.IsAccessBlocked);
        Assert.Empty(fileSystem.AccessedPaths);
    }

    [Fact]
    public void Resolve_UsesApprovedMovedHintWithoutInspectingUnapprovedOriginal()
    {
        var movedRoot = Path.Combine(_tempDir, "moved");
        var hinted = Path.Combine(movedRoot, "media", "clip.mp4");
        var original = Path.Combine(_tempDir, "old", "clip.mp4");
        var fileSystem = new RecordingMediaFileSystem(existingFile: hinted);
        var resolver = new PathResolver(new MediaPathAccessPolicy(), fileSystem);
        resolver.AccessPolicy.ApproveRoot(movedRoot, movedRoot);

        var resolved = resolver.Resolve(Entry("media/clip.mp4", original), movedRoot);

        Assert.True(resolved.Exists);
        Assert.Equal(hinted, resolved.ResolvedPath);
        Assert.DoesNotContain(fileSystem.AccessedPaths, path =>
            path.StartsWith(Path.GetDirectoryName(original)!, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\0invalid")]
    public void Resolve_InvalidStoredPathIsBlockedWithoutFilesystemAccess(string path)
    {
        var fileSystem = new RecordingMediaFileSystem();
        var resolver = new PathResolver(new MediaPathAccessPolicy(), fileSystem);

        var resolved = resolver.Resolve(Entry(absolute: path), _tempDir);

        Assert.False(resolved.Exists);
        Assert.True(resolved.IsAccessBlocked);
        Assert.Empty(fileSystem.AccessedPaths);
    }

    [Fact]
    public void IsApprovedAndSafe_RejectsAReparsePointAncestor()
    {
        var projectRoot = Path.Combine(_tempDir, "project");
        var reparseRoot = Path.Combine(_tempDir, "linked-media");
        var fileSystem = new RecordingMediaFileSystem(reparseRoot);
        var resolver = new PathResolver(new MediaPathAccessPolicy(), fileSystem);
        resolver.AccessPolicy.ApproveRoot(_tempDir, projectRoot);

        var safe = resolver.IsApprovedAndSafe(Path.Combine(reparseRoot, "clip.mp4"), projectRoot);

        Assert.False(safe);
        Assert.Contains(reparseRoot, fileSystem.AccessedPaths);
    }

    [Fact]
    public void Resolve_RequiresApprovalForTheCurrentProjectScope()
    {
        var media = Path.Combine(_tempDir, "private", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(media)!);
        File.WriteAllText(media, "x");
        var resolver = MakeResolver();
        resolver.AccessPolicy.ApproveRoot(Path.GetDirectoryName(media)!, Path.Combine(_tempDir, "other-project"));

        var resolved = resolver.Resolve(Entry(absolute: media), Path.Combine(_tempDir, "current-project"));

        Assert.False(resolved.Exists);
        Assert.True(resolved.IsAccessBlocked);
    }

    [Fact]
    public void Resolve_ReturnsAmbiguousWhenBothApprovedCandidatesExist()
    {
        var projectRoot = Path.Combine(_tempDir, "project");
        var hinted = Path.Combine(projectRoot, "media", "clip.mp4");
        var original = Path.Combine(_tempDir, "original", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(hinted)!);
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        File.WriteAllText(hinted, "hinted");
        File.WriteAllText(original, "original");
        var resolver = MakeResolver();
        resolver.AccessPolicy.ApproveRoot(Path.GetDirectoryName(hinted)!, projectRoot);
        resolver.AccessPolicy.ApproveRoot(Path.GetDirectoryName(original)!, projectRoot);

        var resolved = resolver.Resolve(Entry("media/clip.mp4", original), projectRoot);

        Assert.False(resolved.Exists);
        Assert.True(resolved.IsAmbiguous);
        Assert.False(resolved.IsAccessBlocked);
    }

    [Fact]
    public void ComputeRelativePath_IsForwardSlashAndRelativeToRoot()
    {
        var root = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(root);
        var media = Path.Combine(root, "media", "clip.mp4");

        var relative = MakeResolver().ComputeRelativePath(media, root);

        Assert.Equal("media/clip.mp4", relative);
        Assert.DoesNotContain("\\", relative);
    }

    [Fact]
    public void UpdateRelativeHint_SetsHintWhenWithinRoot()
    {
        var root = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(root);
        var media = Path.Combine(root, "media", "clip.mp4");

        var entry = Entry(absolute: media);
        MakeResolver().UpdateRelativeHint(entry, root);

        Assert.Equal("media/clip.mp4", entry.RelativePathHint);
    }

    [Fact]
    public void UpdateRelativeHint_KeepsNullHintWhenEscapesRoot()
    {
        var root = Path.Combine(_tempDir, "project");
        Directory.CreateDirectory(root);
        var media = Path.Combine(_tempDir, "..", "outside.mp4"); // resolves outside the root

        var entry = Entry(absolute: media);
        MakeResolver().UpdateRelativeHint(entry, root);

        Assert.Null(entry.RelativePathHint);
    }

    private sealed class RecordingMediaFileSystem(string? reparseRoot = null, string? existingFile = null) : IMediaFileSystem
    {
        public IEnumerable<string> EnumerateFiles(string path, string pattern, EnumerationOptions options) => throw new NotSupportedException();
        public IEnumerable<string> EnumerateDirectories(string path, string pattern, EnumerationOptions options) => throw new NotSupportedException();
        public MediaFileMetadata GetMetadata(string path) => throw new NotSupportedException();
        public Stream OpenRead(string path) => throw new NotSupportedException();
        public List<string> AccessedPaths { get; } = new();

        public bool FileExists(string path)
        {
            AccessedPaths.Add(path);
            return existingFile is not null && string.Equals(path, existingFile, StringComparison.OrdinalIgnoreCase);
        }

        public bool DirectoryExists(string path)
        {
            AccessedPaths.Add(path);
            return reparseRoot is not null
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(reparseRoot),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        public FileAttributes GetAttributes(string path)
        {
            AccessedPaths.Add(path);
            return reparseRoot is not null
                && string.Equals(Path.GetFullPath(path), Path.GetFullPath(reparseRoot),
                    OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? FileAttributes.ReparsePoint
                : FileAttributes.Normal;
        }
    }
}

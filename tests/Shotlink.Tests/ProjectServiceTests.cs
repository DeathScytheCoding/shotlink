using System.Text.Json;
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
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Unit tests for the Core-only project lifecycle (<see cref="ProjectService"/>), the
/// <see cref="RecentProjectStore"/>, and the <see cref="IProjectResult"/> result type.
/// </summary>
public sealed class ProjectServiceTests : IDisposable
{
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

    private readonly string _tempDir;

    public ProjectServiceTests()
    {
        _tempDir = Directory.CreateTempSubdirectory().FullName;
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private ProjectService CreateProjectService(IRecentProjectStore? recentStore = null)
    {
        var logger = NullLogger<ProjectService>.Instance;
        // Give each service its own recent-history store under this test's temp dir so a test's
        // history never leaks into another's. Without this the store defaults to the global
        // %APPDATA%/Shotlink/recent-projects.json file, which accumulates entries across every test
        // (and across runs) and pollutes history assertions. Mirrors RecentProjectStoreTests.
        recentStore ??= new RecentProjectStore(
            NullLogger<RecentProjectStore>.Instance,
            Path.Combine(_tempDir, $"recent-{Guid.NewGuid():N}.json"));
        var exporter = new ProjectExporter(NullLogger<ProjectExporter>.Instance, new PathResolver());
        return new ProjectService(recentStore, logger, exporter, new PathResolver());
    }

    private sealed class DelayedRecentStore(string delayedPath) : IRecentProjectStore
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<IReadOnlyList<RecentProject>> GetAsync() => Task.FromResult<IReadOnlyList<RecentProject>>([]);
        public Task RemoveAsync(Guid projectId) => Task.CompletedTask;
        public Task ClearAsync() => Task.CompletedTask;
        public async Task AddAsync(Guid projectId, string name, string path)
        {
            if (path != delayedPath) return;
            Entered.TrySetResult();
            await Release.Task;
        }
    }

    [Fact]
    public async Task OpenAsync_CompletedAfterCloseDoesNotReactivateProject()
    {
        var created = await CreateProjectService().CreateAsync("DelayedOpen", _tempDir);
        Assert.True(created.Success);
        var recent = new DelayedRecentStore(created.Session!.ProjectPath!);
        var service = CreateProjectService(recent);
        var opening = service.OpenAsync(created.Session.ProjectPath!);
        await recent.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.CloseAsync();
        recent.Release.TrySetResult();

        Assert.False((await opening).Success);
        Assert.Null(service.ActiveProject);
    }

    [Fact]
    public async Task SaveAsAsync_CompletedAfterCloseDoesNotReactivateCopy()
    {
        var created = await CreateProjectService().CreateAsync("DelayedSave", _tempDir);
        Assert.True(created.Success);
        var destination = Path.Combine(_tempDir, "DelayedCopy.shotlink");
        var recent = new DelayedRecentStore(destination);
        var service = CreateProjectService(recent);
        Assert.True((await service.OpenAsync(created.Session!.ProjectPath!)).Success);
        var saving = service.SaveAsAsync(destination);
        await recent.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.CloseAsync();
        recent.Release.TrySetResult();

        Assert.False((await saving).Success);
        Assert.Null(service.ActiveProject);
        Assert.True(File.Exists(destination));
    }

    private static DbContextOptions<ProductionContext> NewProjectOptions(string path)
    {
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={path};Pooling=False");
        return builder.Options;
    }

    private static ProjectSession SeedProject(string path)
    {
        var options = NewProjectOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.Shots.Add(new Shot { Name = "Seed Shot" });
        ctx.SaveChangesAsync();
        return new ProjectSession(Guid.NewGuid(), path, Path.GetFileNameWithoutExtension(path), options);
    }

    [Fact]
    public async Task CreateAsync_CreatesFileWithMigrationHistory()
    {
        var dir = Path.Combine(_tempDir, "Projects");
        var svc = CreateProjectService();

        var result = await svc.CreateAsync("My Project", dir);

        Assert.True(result.Success);
        var path = result.Session!.ProjectPath;
        Assert.True(File.Exists(path));
        Assert.EndsWith(".shotlink", path);

        // The file must carry migration history (not EnsureCreated) so it is future-migratable.
        await using var probe = new ProductionContext(NewProjectOptions(path));
        var history = await probe.Database.GetAppliedMigrationsAsync();
        Assert.NotEmpty(history);
    }

    [Fact]
    public async Task CreateAsync_SetsUnsavedFalseAndIsDirtyFalse()
    {
        var svc = CreateProjectService();

        var result = await svc.CreateAsync("Fresh", _tempDir);

        Assert.True(result.Success);
        Assert.False(result.Session!.IsUnsaved);
        Assert.False(result.Session.IsDirty);
    }

    [Fact]
    public async Task CreateAsync_EmptyNameDefaultsToNewProject()
    {
        var svc = CreateProjectService();

        var result = await svc.CreateAsync("   ", _tempDir);

        Assert.True(result.Success);
        Assert.EndsWith(".shotlink", result.Session!.ProjectPath);
        Assert.Equal("New Project", result.Session.Name);
    }

    [Fact]
    public async Task CreateAsync_InvalidDirectoryReturnsFailure()
    {
        var svc = CreateProjectService();

        var result = await svc.CreateAsync("Nope", null!);

        Assert.False(result.Success);
        Assert.Null(result.Session);
    }

    [Fact]
    public async Task OpenAsync_LoadsExistingProject()
    {
        var path = Path.Combine(_tempDir, "Existing.shotlink");
        SeedProject(path);

        var svc = CreateProjectService();
        var result = await svc.OpenAsync(path);

        Assert.True(result.Success);
        Assert.Equal(path, result.Session!.ProjectPath);
        Assert.Equal("Existing", result.Session.Name);
    }

    [Fact]
    public async Task GetStoredMediaRootsAsync_UsesMetadataWithoutRequiringExistingFiles()
    {
        var projectPath = Path.Combine(_tempDir, "review", "project.shotlink");
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        var session = SeedProject(projectPath);
        await using (var context = new ProductionContext(session.Options))
        {
            context.FileEntries.AddRange(
                new FileEntry
                {
                    FileName = "external-missing.mp4",
                    FilePath = Path.Combine(_tempDir, "external", "external-missing.mp4"),
                },
                new FileEntry
                {
                    FileName = "relative-missing.mp4",
                    FilePath = Path.Combine(_tempDir, "old-location", "relative-missing.mp4"),
                    RelativePathHint = "media/relative-missing.mp4",
                });
            await context.SaveChangesAsync();
        }

        var service = CreateProjectService();
        service.SetActive(session);
        var roots = await service.GetStoredMediaRootsAsync();

        var expected = new[]
        {
            Path.GetFullPath(Path.Combine(_tempDir, "external")),
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectPath)!, "media")),
            Path.GetFullPath(Path.Combine(_tempDir, "old-location")),
        }.OrderBy(path => path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(expected, roots.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
        Assert.All(roots, root => Assert.False(Directory.Exists(root)));
    }

    [Fact]
    public async Task OpenAsync_MissingFileReturnsFailure()
    {
        var svc = CreateProjectService();

        var missingPath = Path.Combine(_tempDir, "nope.shotlink");
        var result = await svc.OpenAsync(missingPath);

        Assert.False(result.Success);
        Assert.Null(result.Session);
        Assert.False(File.Exists(missingPath));
    }

    [Fact]
    public async Task OpenAsync_InvalidPathReturnsFailure()
    {
        var svc = CreateProjectService();

        var result = await svc.OpenAsync("bad\0path.shotlink");

        Assert.False(result.Success);
        Assert.Null(result.Session);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OpenAsync_IncompatibleSchemaLeavesPreviousProjectActive(bool unknownMigration)
    {
        var service = CreateProjectService();
        var previous = await service.CreateAsync("Previous", _tempDir);
        var broken = await service.CreateAsync("Broken", _tempDir);
        Assert.True(previous.Success);
        Assert.True(broken.Success);
        await using (var context = new ProductionContext(broken.Session!.Options))
        {
            if (unknownMigration)
                await context.Database.ExecuteSqlRawAsync(
                    "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99999999999999_Future', '10.0.0')");
            else
                await context.Database.ExecuteSqlRawAsync("DROP TABLE ShotClips");
        }
        var reopened = await service.OpenAsync(previous.Session!.ProjectPath!);
        Assert.True(reopened.Success);
        var rejected = await service.OpenAsync(broken.Session.ProjectPath!);
        Assert.False(rejected.Success);
        Assert.Equal(previous.Session.ProjectPath, service.ActiveProject!.ProjectPath);
    }

    [Fact]
    public async Task OpenAsync_UnexpectedSchemaLeavesPreviousProjectActive()
    {
        using var service = CreateProjectService();
        var received = await service.CreateAsync("Received", _tempDir);
        await using (var context = new ProductionContext(received.Session!.Options))
        {
            await context.Database.ExecuteSqlRawAsync("CREATE TABLE ExtraProjectData (Value TEXT)");
        }

        var previous = await service.CreateAsync("Previous", _tempDir);
        var opened = await service.OpenAsync(received.Session.ProjectPath!);

        Assert.False(opened.Success);
        Assert.Same(previous.Session, service.ActiveProject);
    }

    [Fact]
    public async Task SaveAsAsync_CannotReplaceProjectOpenInAnotherWindowOnWindows()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var firstWindow = CreateProjectService();
        using var secondWindow = CreateProjectService();
        var source = await firstWindow.CreateAsync("Source", _tempDir);
        var target = await secondWindow.CreateAsync("Target", _tempDir);
        Assert.True(source.Success && target.Success);
        var targetPath = target.Session!.ProjectPath!;
        var before = await File.ReadAllBytesAsync(targetPath);

        Assert.False((await firstWindow.SaveAsAsync(targetPath)).Success);
        Assert.Equal(before, await File.ReadAllBytesAsync(targetPath));

        await secondWindow.CloseAsync();
        Assert.True((await firstWindow.SaveAsAsync(targetPath)).Success);
    }

    [Fact]
    public async Task OpenAsync_OversizedProjectIsRejectedBeforeDatabaseInspection()
    {
        var path = Path.Combine(_tempDir, "oversized.shotlink");
        await using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            stream.SetLength(ProjectService.MaxProjectFileBytes + 1);

        var result = await CreateProjectService().OpenAsync(path);

        Assert.False(result.Success);
        Assert.Contains("512 MiB", result.Message);
        Assert.True(File.Exists(path));
        Assert.Equal(ProjectService.MaxProjectFileBytes + 1, new FileInfo(path).Length);
    }

    [Fact]
    public async Task OpenAsync_LegacyStoreFlaggedAsLegacy()
    {
        var path = Path.Combine(_tempDir, "Legacy.shotlink");
        var options = NewProjectOptions(path);

        // Legacy store: schema + migration history but no manifest row.
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.Shots.Add(new Shot { Name = "Legacy" });
        ctx.SaveChanges();

        var svc = CreateProjectService();
        var result = await svc.OpenAsync(path);

        Assert.True(result.Success);
        Assert.True(result.IsLegacyStore);
    }

    [Fact]
    public async Task OpenAsync_FreshStoreIsNotFlaggedAsLegacy()
    {
        // CreateAsync stamps a manifest with the current format version, so the store is not legacy.
        var svc = CreateProjectService();
        var created = await svc.CreateAsync("Fresh", _tempDir);
        Assert.True(created.Success);
        var path = created.Session!.ProjectPath!;

        var opened = await svc.OpenAsync(path);

        Assert.True(opened.Success);
        Assert.False(opened.IsLegacyStore);
    }

    [Fact]
    public async Task ReopenAndSaveAs_PreserveManifestProjectIdentity()
    {
        var service = CreateProjectService();
        var created = await service.CreateAsync("Stable", _tempDir);
        Assert.True(created.Success);
        var session = created.Session!;
        var backupPath = Path.Combine(_tempDir, "Backup.shotlink");
        Assert.True((await service.SaveAsAsync(backupPath)).Success);
        await service.CloseAsync();

        var reopened = CreateProjectService();
        foreach (var path in new[] { session.ProjectPath!, backupPath })
        {
            var result = await reopened.OpenAsync(path);
            Assert.True(result.Success);
            Assert.Equal(session.ProjectId, result.Session!.ProjectId);
            var manifestPath = Path.ChangeExtension(path, ".json");
            var exporter = new ShotlinkBinManifestExporter(null, reopened);
            await exporter.ExportAsync(Array.Empty<ExportableShot>(), manifestPath, default);
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestPath));
            Assert.Equal(session.ProjectId, manifest.RootElement.GetProperty("project").GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task UpgradeAsync_UpgradesLegacyStoreInPlace()
    {
        var path = Path.Combine(_tempDir, "LegacyUpgrade.shotlink");
        var options = NewProjectOptions(path);

        // Legacy store: schema + migration history but no manifest row.
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();
        ctx.Shots.Add(new Shot { Name = "Legacy" });
        ctx.SaveChanges();

        var svc = CreateProjectService();
        var opened = await svc.OpenAsync(path);
        Assert.True(opened.Success);
        Assert.True(opened.IsLegacyStore);

        var upgrade = await svc.UpgradeAsync();

        Assert.True(upgrade.Success);
        // The upgrade rewrites the file on disk to the current format, so the store is clean.
        Assert.False(upgrade.Session!.IsDirty);

        // The manifest now exists at the current format version, so the store is no longer legacy.
        await using var probe = new ProductionContext(NewProjectOptions(path));
        var manifest = await probe.ProjectManifests.FirstAsync();
        Assert.Equal(ShotlinkProjectManifest.CurrentFormatVersion, manifest.FormatVersion);
    }

    [Fact]
    public async Task UpgradeAsync_BaselineSchemaPreservesMediaAndRecoveryCopy()
    {
        var path = Path.Combine(_tempDir, "Baseline.shotlink");
        var mediaPath = Path.Combine(_tempDir, "clip.mp4");
        var shotId = Guid.NewGuid().ToString().ToUpperInvariant();
        var clipId = Guid.NewGuid().ToString().ToUpperInvariant();
        await using (var context = new ProductionContext(NewProjectOptions(path)))
        {
            await context.GetService<IMigrator>().MigrateAsync("20261022204541_0001_Baseline");
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO Shots (Id, Name, Status, CreatedAt) VALUES ({shotId}, 'Legacy shot', 0, '2026-01-01 00:00:00')");
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO FileEntries (Id, FileName, FilePath, FileSize, LastModifiedUtc) VALUES ({clipId}, 'clip.mp4', {mediaPath}, 0, '2026-01-01 00:00:00')");
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO ShotClips (ShotId, ClipId, \"Order\") VALUES ({shotId}, {clipId}, 0)");
        }
        var original = await File.ReadAllBytesAsync(path);
        var service = CreateProjectService();

        var opened = await service.OpenAsync(path);
        Assert.True(opened.Success, opened.Message);
        Assert.True(opened.IsLegacyStore);
        var upgraded = await service.UpgradeAsync();
        Assert.True(upgraded.Success, upgraded.Message);

        await using var copy = new ProductionContext(upgraded.Session!.Options);
        Assert.Empty(await copy.Database.GetPendingMigrationsAsync());
        var entry = await copy.FileEntries.SingleAsync();
        var link = await copy.ShotClips.SingleAsync();
        Assert.Equal(mediaPath, entry.FilePath);
        Assert.Equal(Guid.Parse(clipId), entry.Id);
        Assert.Equal(entry.Id, link.ClipId);
        Assert.Equal(Guid.Parse(shotId), link.ShotId);
        var recovery = Assert.Single(Directory.GetFiles(_tempDir, "Baseline.shotlink.pre-upgrade-*"));
        Assert.Equal(original, await File.ReadAllBytesAsync(recovery));
    }

    [Fact]
    public async Task OpenAsync_FormatVersion1Project_IsLegacy_AndUpgradePreservesShotOrder()
    {
        // A project saved before V1-06: schema at migration 004 (no Shot.Order) and a v1 manifest.
        // EF stores Guids as uppercase TEXT, so raw-SQL ids must match that casing.
        var path = Path.Combine(_tempDir, "V1Project.shotlink");
        var projectId = Guid.NewGuid();
        await using (var ctx = new ProductionContext(NewProjectOptions(path)))
        {
            await ctx.GetService<IMigrator>().MigrateAsync("20261023040226_004_ShotlinkProjectManifest_MediaFolderHint");
            await ctx.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"ProjectManifests\" (\"ProjectId\", \"Name\", \"FormatVersion\", \"CreatedUtc\", \"UpdatedUtc\") VALUES ({projectId.ToString().ToUpperInvariant()}, 'V1Project', 1, '2026-01-01 00:00:00', '2026-01-01 00:00:00')");
            await ctx.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"Shots\" (\"Id\", \"Name\", \"Status\", \"CreatedAt\") VALUES ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'Second', 0, '2026-02-01 00:00:00')");
            await ctx.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO \"Shots\" (\"Id\", \"Name\", \"Status\", \"CreatedAt\") VALUES ({Guid.NewGuid().ToString().ToUpperInvariant()}, 'First', 0, '2026-01-01 00:00:00')");
        }

        var originalBytes = await File.ReadAllBytesAsync(path);
        var upgradeLogs = new List<string>();
        var exporter = new ProjectExporter(new CapturingLogger<ProjectExporter>(upgradeLogs), new PathResolver());
        var svc = new ProjectService(
            new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
                Path.Combine(_tempDir, "legacy-recent.json")),
            NullLogger<ProjectService>.Instance, exporter, new PathResolver());
        var opened = await svc.OpenAsync(path);
        Assert.True(opened.Success);
        Assert.True(opened.IsLegacyStore); // prompts the upgrade because the format version is 1
        Assert.Equal(projectId, opened.Session!.ProjectId);

        var upgrade = await svc.UpgradeAsync();
        Assert.True(upgrade.Success, upgrade.Message + Environment.NewLine + string.Join(Environment.NewLine, upgradeLogs));

        await using var probe = new ProductionContext(NewProjectOptions(path));
        Assert.Equal(new[] { "First", "Second" }, await probe.Shots.OrderBy(s => s.Order).Select(s => s.Name).ToListAsync());
        var manifest = await probe.ProjectManifests.SingleAsync();
        Assert.Equal(ShotlinkProjectManifest.CurrentFormatVersion, manifest.FormatVersion);
        Assert.Equal(projectId, manifest.ProjectId);
        Assert.NotNull(exporter.RecoveryPath);
        Assert.True(File.Exists(exporter.RecoveryPath));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(exporter.RecoveryPath!));
        await svc.CloseAsync();
        var recoveryService = CreateProjectService();
        var recovered = await recoveryService.OpenAsync(exporter.RecoveryPath!);
        Assert.True(recovered.Success, recovered.Message);
        Assert.True(recovered.IsLegacyStore);
        Assert.Equal(projectId, recovered.Session!.ProjectId);
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(exporter.RecoveryPath!));
        await recoveryService.CloseAsync();
    }

    [Fact]
    public async Task OpenAsync_InvalidFileReturnsFailure()
    {
        var path = Path.Combine(_tempDir, "not-a-db.txt");
        File.WriteAllText(path, "this is not a sqlite database");

        var svc = CreateProjectService();
        var result = await svc.OpenAsync(path);

        Assert.False(result.Success);
        Assert.Null(result.Session);
    }

    [Fact]
    public async Task OpenAsync_Failure_LeavesPreviousProjectActive()
    {
        var path = Path.Combine(_tempDir, "Active.shotlink");
        var svc = CreateProjectService();
        await svc.CreateAsync("Active", _tempDir);

        var result = await svc.OpenAsync(Path.Combine(_tempDir, "missing.shotlink"));

        Assert.False(result.Success);
        Assert.Equal("Active", svc.ActiveProject!.Name);
    }

    [Fact]
    public async Task SaveAsAsync_CreatesIndependentCopy()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        var session = SeedProject(original);
        var svc = CreateProjectService();
        svc.SetActive(session);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        var result = await svc.SaveAsAsync(copy);

        Assert.True(result.Success);
        Assert.Equal(copy, result.Session!.ProjectPath);
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(copy));
        // The projectId is stable across Save As (it identifies the project), only the path changes.
        Assert.Equal(session.ProjectId, result.Session.ProjectId);
    }

    [Fact]
    public async Task SaveAsAsync_CopyIsIndependentOfOriginal()
    {
        var original = Path.Combine(_tempDir, "Original.shotlink");
        var session = SeedProject(original);
        var svc = CreateProjectService();
        svc.SetActive(session);

        var copy = Path.Combine(_tempDir, "Copy.shotlink");
        await svc.SaveAsAsync(copy);

        // Add a shot to the copied project; it must not appear in the original.
        await using (var copyCtx = new ProductionContext(NewProjectOptions(copy)))
        {
            copyCtx.Shots.Add(new Shot { Name = "Copy Only" });
            await copyCtx.SaveChangesAsync();
        }

        await using var originalCtx = new ProductionContext(NewProjectOptions(original));
        var originalCount = await originalCtx.Shots.CountAsync();
        Assert.Equal(1, originalCount);
    }

    [Fact]
    public async Task SaveAsPreservesOriginalContent()
    {
        var sourceRoot = Path.Combine(_tempDir, "source");
        var destinationRoot = Path.Combine(_tempDir, "destination");
        Directory.CreateDirectory(Path.Combine(sourceRoot, "media"));
        Directory.CreateDirectory(Path.Combine(destinationRoot, "media"));
        var sourceMedia = Path.Combine(sourceRoot, "media", "same-name.mp4");
        var destinationMedia = Path.Combine(destinationRoot, "media", "same-name.mp4");
        await File.WriteAllBytesAsync(sourceMedia, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(destinationMedia, [5, 6, 7, 8]);

        var original = Path.Combine(sourceRoot, "Original.shotlink");
        MediaPathAccessPolicy.Shared.ApproveRoot(sourceRoot, sourceRoot);
        var session = SeedProject(original);
        var clipId = Guid.NewGuid();
        var shotId = Guid.NewGuid();
        await using (var context = new ProductionContext(NewProjectOptions(original)))
        {
            var shot = new Shot { Id = shotId, Name = "Shot" };
            var file = new FileEntry
            {
                Id = clipId,
                FileName = Path.GetFileName(sourceMedia),
                FilePath = sourceMedia,
                RelativePathHint = "media/same-name.mp4",
                FileSize = 4,
                LastModifiedUtc = DateTime.UtcNow,
            };
            context.Shots.Add(shot);
            context.FileEntries.Add(file);
            context.ShotClips.Add(new ShotClip { ShotId = shotId, ClipId = clipId, Order = 0 });
            await context.SaveChangesAsync();
        }

        var service = CreateProjectService();
        service.SetActive(session);
        var savedPath = Path.Combine(destinationRoot, "Copy.shotlink");
        var result = await service.SaveAsAsync(savedPath);
        Assert.True(result.Success, result.Message);

        await service.CloseAsync();
        var reopened = await service.OpenAsync(savedPath);
        Assert.True(reopened.Success, reopened.Message);
        MediaPathAccessPolicy.Shared.ApproveRoot(sourceRoot, destinationRoot);

        await using var copied = new ProductionContext(NewProjectOptions(savedPath));
        var copiedFile = await copied.FileEntries.SingleAsync();
        var manifest = await copied.ProjectManifests.SingleAsync();
        Assert.Equal(Path.GetFullPath(savedPath), manifest.SourcePathHint);
        Assert.Equal(clipId, copiedFile.Id);
        Assert.Equal(sourceMedia, copiedFile.FilePath);
        Assert.Null(copiedFile.RelativePathHint);
        Assert.Equal(shotId, (await copied.ShotClips.SingleAsync()).ShotId);
        Assert.Equal([1, 2, 3, 4], await File.ReadAllBytesAsync(sourceMedia));
        Assert.Equal([5, 6, 7, 8], await File.ReadAllBytesAsync(destinationMedia));

        var resolved = new PathResolver().Resolve(copiedFile, destinationRoot);
        Assert.True(resolved.Exists);
        Assert.Equal(sourceMedia, resolved.ResolvedPath);

        var exportedShots = await ExportQuery.LoadShotsAsync(NewProjectOptions(savedPath), destinationRoot);
        var jsonPath = Path.Combine(_tempDir, "share.json");
        var jsonExporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        await jsonExporter.ExportWithPrivacyAsync(exportedShots, jsonPath, CancellationToken.None,
            ManifestPrivacyMode.Full, destinationRoot);
        using (var json = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath)))
        {
            var binWithClips = json.RootElement.GetProperty("bins").EnumerateArray()
                .Single(bin => bin.GetProperty("clips").GetArrayLength() > 0);
            var exportedPath = binWithClips
                .GetProperty("clips")[0].GetProperty("path").GetString();
            Assert.Equal(sourceMedia.Replace('\\', '/'), exportedPath);
        }

        var folderExporter = new ClipFolderExporter(NullLogger<ClipFolderExporter>.Instance, new PathResolver());
        var folderResult = await folderExporter.ExportAsync(NewProjectOptions(savedPath),
            Path.Combine(_tempDir, "folder-export"), "Delivery");
        Assert.Equal(1, folderResult.CopiedCount);
        var deliveredFile = Directory.EnumerateFiles(Path.Combine(_tempDir, "folder-export", "Delivery"),
            "*", SearchOption.AllDirectories).Single();
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(deliveredFile));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await File.ReadAllBytesAsync(sourceMedia));
        Assert.Equal(new byte[] { 5, 6, 7, 8 }, await File.ReadAllBytesAsync(destinationMedia));
    }

    [Fact]
    public async Task SaveAsAsync_SamePathReturnsSaved()
    {
        var path = Path.Combine(_tempDir, "Existing.shotlink");
        var session = SeedProject(path);
        var svc = CreateProjectService();
        svc.SetActive(session);

        var result = await svc.SaveAsAsync(path);

        Assert.True(result.Success);
        Assert.Equal(path, result.Session!.ProjectPath);
    }

    [Fact]
    public async Task SaveAsAsync_Failure_KeepsPreviousProjectActive()
    {
        var path = Path.Combine(_tempDir, "Active.shotlink");
        var session = SeedProject(path);
        var svc = CreateProjectService();
        svc.SetActive(session);

        // Save As to a non-existent directory should fail gracefully.
        var badPath = Path.Combine(_tempDir, "does-not-exist", "out.shotlink");
        var result = await svc.SaveAsAsync(badPath);

        Assert.False(result.Success);
        Assert.Equal(path, svc.ActiveProject!.ProjectPath);
    }

    [Fact]
    public async Task MarkDirty_TogglesDirtyFlagOnActiveProject()
    {
        var path = Path.Combine(_tempDir, "Active.shotlink");
        var session = SeedProject(path);
        var svc = CreateProjectService();
        svc.SetActive(session);

        svc.MarkDirty();
        Assert.True(session.IsDirty);

        await svc.SaveAsync();
        Assert.False(session.IsDirty);
    }

    [Fact]
    public async Task SaveAsync_OnUnsavedProjectReturnsFailure()
    {
        var options = NewProjectOptions(Path.Combine(_tempDir, "unsaved.shotlink"));
        var session = new ProjectSession(Guid.NewGuid(), null, "Draft", options);
        var svc = CreateProjectService();
        svc.SetActive(session);

        var result = await svc.SaveAsync();

        Assert.False(result.Success);
    }

    [Fact]
    public async Task CloseAsync_ClearsActiveProject()
    {
        var path = Path.Combine(_tempDir, "Active.shotlink");
        var session = SeedProject(path);
        var svc = CreateProjectService();
        svc.SetActive(session);

        await svc.CloseAsync();

        Assert.Null(svc.ActiveProject);
    }

    [Fact]
    public async Task CloseAsync_KeepsRecentProjectHistory()
    {
        // Arrange: create a project (which adds it to recent history), then close it.
        var svc = CreateProjectService();
        var result = await svc.CreateAsync("Recent Project", _tempDir);
        Assert.True(result.Success);
        var path = result.Session!.ProjectPath!;

        // Act
        await svc.CloseAsync();

        // Assert: the closed project remains in recent history (reopenable), and the active
        // project is cleared.
        Assert.Null(svc.ActiveProject);
        var recent = await svc.LoadRecentAsync();
        Assert.Contains(recent, r => r.Path == path);
    }

    [Fact]
    public async Task ProjectChangedEvent_FiresOnSetActive()
    {
        var svc = CreateProjectService();
        IProjectSession? lastSeen = null;
        svc.ProjectChanged += s => lastSeen = s;

        var path = Path.Combine(_tempDir, "Active.shotlink");
        var session = SeedProject(path);
        svc.SetActive(session);

        Assert.Same(session, lastSeen);
    }

    [Fact]
    public async Task NoDataLeakage_BetweenProjects()
    {
        var a = Path.Combine(_tempDir, "A.shotlink");
        var b = Path.Combine(_tempDir, "B.shotlink");
        SeedProject(a);
        SeedProject(b);

        var svc = CreateProjectService();
        Assert.True((await svc.OpenAsync(a)).IsLegacyStore);
        Assert.True((await svc.UpgradeAsync()).Success);
        await using (var ctxA = new ProductionContext(NewProjectOptions(a)))
        {
            ctxA.Shots.Add(new Shot { Name = "In A" });
            await ctxA.SaveChangesAsync();
        }

        Assert.True((await svc.OpenAsync(b)).IsLegacyStore);
        Assert.Equal("A", svc.ActiveProject!.Name);
        Assert.True((await svc.UpgradeAsync()).Success);
        Assert.Equal("B", svc.ActiveProject!.Name);

        await using var ctxB = new ProductionContext(NewProjectOptions(b));
        var bCount = await ctxB.Shots.CountAsync();
        Assert.Equal(1, bCount);
    }
}

public sealed class RecentProjectStoreTests : IDisposable
{
    private readonly string _tempDir;

    public RecentProjectStoreTests()
    {
        _tempDir = Directory.CreateTempSubdirectory().FullName;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private RecentProjectStore CreateStore() =>
        new(NullLogger<RecentProjectStore>.Instance, Path.Combine(_tempDir, "recent-projects.json"));

    [Fact]
    public async Task Add_CreatesHistoryDirectoryLazily()
    {
        var directory = Path.Combine(_tempDir, "profile", "Shotlink");
        var store = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(directory, "recent-projects.json"));
        Assert.Empty(await store.GetAsync());
        Assert.False(Directory.Exists(directory));

        await store.AddAsync(Guid.NewGuid(), "Project", "project.shotlink");

        Assert.Equal("Project", Assert.Single(await store.GetAsync()).Name);
    }

    [Fact]
    public async Task Add_BlockedHistoryDirectoryDoesNotPreventUse()
    {
        var blocker = Path.Combine(_tempDir, "blocked");
        await File.WriteAllTextAsync(blocker, "existing file");
        var store = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance,
            Path.Combine(blocker, "recent-projects.json"));
        await store.AddAsync(Guid.NewGuid(), "Project", "project.shotlink");
        Assert.Empty(await store.GetAsync());
        Assert.Equal("existing file", await File.ReadAllTextAsync(blocker));
    }

    [Fact]
    public async Task Add_ReturnsMostRecentFirst()
    {
        var store = CreateStore();

        await store.AddAsync(Guid.NewGuid(), "One", "C:\\one.shotlink");
        await store.AddAsync(Guid.NewGuid(), "Two", "C:\\two.shotlink");

        var items = await store.GetAsync();
        Assert.Equal("Two", items[0].Name);
        Assert.Equal("One", items[1].Name);
    }

    [Fact]
    public async Task Add_DeduplicatesSamePath()
    {
        var store = CreateStore();

        await store.AddAsync(Guid.NewGuid(), "One", "C:\\one.shotlink");
        await store.AddAsync(Guid.NewGuid(), "One Again", "C:\\one.shotlink");

        var items = await store.GetAsync();
        Assert.Single(items);
        Assert.Equal("One Again", items[0].Name);
    }

    [Fact]
    public async Task Add_InterruptedTemporaryWriteKeepsPreviousHistoryReadable()
    {
        var path = Path.Combine(_tempDir, "recent-projects.json");
        var original = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance, path);
        var originalId = Guid.NewGuid();
        await original.AddAsync(originalId, "Previous", "C:\\previous.shotlink");
        var interrupted = new RecentProjectStore(NullLogger<RecentProjectStore>.Instance, path,
            async (tempPath, _) =>
            {
                await File.WriteAllTextAsync(tempPath, "{ partial");
                throw new IOException("Injected interruption after partial temporary write.");
            });

        await interrupted.AddAsync(Guid.NewGuid(), "New", "C:\\new.shotlink");

        var history = await original.GetAsync();
        var item = Assert.Single(history);
        Assert.Equal(originalId, item.ProjectId);
        Assert.Equal("Previous", item.Name);
        Assert.Equal("C:\\previous.shotlink", item.Path);
        Assert.Empty(Directory.EnumerateFiles(_tempDir, "recent-projects.json.tmp-*"));
    }

    [Fact]
    public async Task Add_CapsAtMaxEntries()
    {
        var store = CreateStore();

        for (var i = 0; i < 20; i++)
            await store.AddAsync(Guid.NewGuid(), $"P{i}", $"C:\\p{i}.shotlink");

        var items = await store.GetAsync();
        Assert.Equal(10, items.Count);
        // The most recently added is first.
        Assert.Equal("P19", items[0].Name);
    }

    [Fact]
    public async Task Remove_DeletesEntry()
    {
        var store = CreateStore();
        var id = Guid.NewGuid();

        await store.AddAsync(id, "One", "C:\\one.shotlink");
        await store.RemoveAsync(id);

        var items = await store.GetAsync();
        Assert.Empty(items);
    }

    [Fact]
    public async Task GetAsync_EmptyStoreReturnsEmpty()
    {
        var store = CreateStore();

        var items = await store.GetAsync();

        Assert.Empty(items);
    }

    [Fact]
    public async Task GetAsync_OversizedHistoryFallsBackToEmpty()
    {
        var store = CreateStore();
        await File.WriteAllTextAsync(store.StorePath, new string('x', RecentProjectStore.MaxStoreBytes + 1));

        var items = await store.GetAsync();

        Assert.Empty(items);
    }

    [Fact]
    public async Task ClearAsync_RemovesAll()
    {
        var store = CreateStore();

        await store.AddAsync(Guid.NewGuid(), "One", "C:\\one.shotlink");
        await store.ClearAsync();

        var items = await store.GetAsync();
        Assert.Empty(items);
    }
}

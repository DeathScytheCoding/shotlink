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
    private readonly string _tempDir;

    public ProjectServiceTests()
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
    public async Task OpenAsync_MissingFileReturnsFailure()
    {
        var svc = CreateProjectService();

        var result = await svc.OpenAsync(Path.Combine(_tempDir, "nope.shotlink"));

        Assert.False(result.Success);
        Assert.Null(result.Session);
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

        var svc = CreateProjectService();
        var opened = await svc.OpenAsync(path);
        Assert.True(opened.Success);
        Assert.True(opened.IsLegacyStore); // prompts the upgrade because the format version is 1
        Assert.Equal(projectId, opened.Session!.ProjectId);

        var upgrade = await svc.UpgradeAsync();
        Assert.True(upgrade.Success, upgrade.Message);

        await using var probe = new ProductionContext(NewProjectOptions(path));
        Assert.Equal(new[] { "First", "Second" }, await probe.Shots.OrderBy(s => s.Order).Select(s => s.Name).ToListAsync());
        var manifest = await probe.ProjectManifests.SingleAsync();
        Assert.Equal(ShotlinkProjectManifest.CurrentFormatVersion, manifest.FormatVersion);
        Assert.Equal(projectId, manifest.ProjectId);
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
    public async Task ClearAsync_RemovesAll()
    {
        var store = CreateStore();

        await store.AddAsync(Guid.NewGuid(), "One", "C:\\one.shotlink");
        await store.ClearAsync();

        var items = await store.GetAsync();
        Assert.Empty(items);
    }
}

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
        _tempDir = Path.Combine(Environment.CurrentDirectory, ".test-temp", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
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
            ctx.FileEntries.Add(new FileEntry { Id = Guid.NewGuid(), FilePath = mediaPath });
            ctx.Shots.Add(new Shot { Id = Guid.NewGuid(), Name = "Seed" });
            await ctx.SaveChangesAsync();
        }

        // Move the entire project (including the media folder) to a new root.
        var movedRoot = Path.Combine(_tempDir, "moved", "project");
        Directory.CreateDirectory(Path.GetDirectoryName(movedRoot)!);
        Directory.Move(projectRoot, movedRoot);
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

        // Copying again to the same destination must not throw and must leave a valid store.
        exporter.CopyAndStamp(original, copy, Guid.NewGuid(), "Copy2");
        Assert.True(File.Exists(copy));

        using var ctx = new ProductionContext(NewOptions(copy));
        var manifest = await ctx.ProjectManifests.FirstAsync();
        Assert.Equal("Copy2", manifest.Name);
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
            new RecentProjectStore(NullLogger<RecentProjectStore>.Instance),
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

    private static PathResolver MakeResolver() => new();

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
        var resolved = MakeResolver().Resolve(entry, root);

        Assert.True(resolved.Exists);
        Assert.Equal(media, Path.GetFullPath(resolved.ResolvedPath));
    }

    [Fact]
    public void Resolve_FallsBackToAbsolutePathWhenNoHint()
    {
        var media = Path.Combine(_tempDir, "clip.mp4");
        File.WriteAllText(media, "x");

        var entry = Entry(absolute: media);
        var resolved = MakeResolver().Resolve(entry, _tempDir);

        Assert.True(resolved.Exists);
        Assert.Equal(media, Path.GetFullPath(resolved.ResolvedPath));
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
}

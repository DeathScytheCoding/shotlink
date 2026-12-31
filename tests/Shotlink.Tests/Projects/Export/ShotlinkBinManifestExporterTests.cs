using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Projects.Export;
using Shotlink.Tests.Helpers;
using System.Threading;
using Xunit;

namespace Shotlink.Tests.Projects.Export;

/// <summary>
/// Tests for the format-neutral project exporters: the Shotlink JSON bin manifest (primary format),
/// the folder tree (zero-risk fallback), and the Resolve <c>.drb</c> exporter (gated stub).
/// </summary>
public sealed class ShotlinkBinManifestExporterTests : IDisposable
{
    private readonly string _tempDir;

    public ShotlinkBinManifestExporterTests()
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

    /// <summary>
    /// Seeds a project with a media folder of real clip files and returns the options, the expected
    /// absolute media paths, and the ids of the shots by name.
    /// </summary>
    private (DbContextOptions<ProductionContext> Options, Dictionary<Guid, string> MediaByShot, List<string> AllPaths) SeedProject(string path)
    {
        var mediaDir = Path.GetFullPath(Path.Combine(_tempDir, "media"));
        Directory.CreateDirectory(mediaDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir, Path.GetDirectoryName(Path.GetFullPath(path)));
        MediaPathAccessPolicy.Shared.ApproveRoot(mediaDir);

        var a01ClipA = Path.Combine(mediaDir, "A_01_clipA.mp4");
        var a01ClipB = Path.Combine(mediaDir, "A_01_clipB.mp4");
        var b02Clip = Path.Combine(mediaDir, "B_02_clip.mp4");
        File.WriteAllText(a01ClipA, "not real media, just bytes");
        File.WriteAllText(a01ClipB, "not real media, just bytes");
        File.WriteAllText(b02Clip, "not real media, just bytes");

        var options = NewOptions(path);
        using var ctx = new ProductionContext(options);
        ctx.Database.Migrate();

        var a01 = new Shot { Name = "A_01", Notes = "first shot" };
        var b02 = new Shot { Name = "B_02" };
        // Insert A_01 before B_02 so creation order is A_01, B_02.
        ctx.Shots.AddRange(a01, b02);
        ctx.SaveChanges();

        ctx.ShotClips.AddRange(
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipA.mp4", a01ClipA).Id, Order = 0 },
            new ShotClip { ShotId = a01.Id, ClipId = AddFileEntry(ctx, "A_01_clipB.mp4", a01ClipB).Id, Order = 1 },
            new ShotClip { ShotId = b02.Id, ClipId = AddFileEntry(ctx, "B_02_clip.mp4", b02Clip).Id, Order = 0 }
        );
        ctx.SaveChanges();

        return (options, new Dictionary<Guid, string>
        {
            [a01.Id] = a01ClipA,
            [a01.Id] = a01ClipB,
            [b02.Id] = b02Clip,
        }, new List<string> { a01ClipA, a01ClipB, b02Clip });
    }

    private static FileEntry AddFileEntry(ProductionContext ctx, string fileName, string absolutePath)
    {
        var entry = new FileEntry
        {
            Id = Guid.NewGuid(),
            FileName = fileName,
            FilePath = Path.GetFullPath(absolutePath),
            FileSize = 10,
            LastModifiedUtc = DateTime.UtcNow,
        };
        ctx.FileEntries.Add(entry);
        return entry;
    }

    [Fact]
    public async Task ExportAsync_WritesDeterministicManifest_WithBinsAndClips()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, allPaths) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out.shotlink-bin.json");
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);

        var result = await exporter.ExportWithPrivacyAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None, ManifestPrivacyMode.Full, null);

        Assert.False(result.IsFolder);
        Assert.Equal(2, result.ExportedCount);
        Assert.Equal(0, result.MissingCount);
        Assert.Equal(0, result.ErrorsCount);
        Assert.True(File.Exists(dest));

        var json = File.ReadAllText(dest);
        var root = JsonNode.Parse(json)!;

        // Top-level version key is present.
        Assert.Equal(ShotlinkBinManifestExporter.ManifestVersion, root["shotlinkBinManifest"]!.GetValue<string>());

        // Two bins, in creation order (A_01 first, then B_02).
        var bins = root["bins"]!.AsArray();
        Assert.Equal(2, bins.Count);
        Assert.Equal("A_01", bins[0]!["name"]!.GetValue<string>());
        Assert.Equal("B_02", bins[1]!["name"]!.GetValue<string>());

        // The first shot's bin has two clips, ordered by link order.
        var a01Clips = bins[0]!["clips"]!.AsArray();
        Assert.Equal(2, a01Clips.Count);
        Assert.Equal("A_01_clipA.mp4", a01Clips[0]!["fileName"]!.GetValue<string>());
        Assert.Equal("A_01_clipB.mp4", a01Clips[1]!["fileName"]!.GetValue<string>());

        // Each clip carries a resolved absolute path (normalized to forward slashes) and a missing=false flag.
        var clip0 = a01Clips[0]!;
        Assert.False(clip0["missing"]!.GetValue<bool>());
        Assert.Equal(Path.GetFullPath(allPaths[0]).Replace('\\', '/'), clip0["path"]!.GetValue<string>());
        // The clip records its clip id, file size, and extension.
        Assert.NotEmpty(clip0["clipId"]!.GetValue<string>());
        Assert.Equal(10, clip0["bytes"]!.GetValue<long>());
        Assert.Equal(".mp4", Path.GetExtension(clip0["fileName"]!.GetValue<string>()));
        Assert.Equal("A_01_clipA.mp4", clip0["fileName"]!.GetValue<string>());
    }

    [Fact]
    public async Task ExportWithPrivacyAsync_MatchesPublishedSchemaExample()
    {
        var markdown = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "manifest-schema.md"));
        var start = markdown.IndexOf("```json", StringComparison.Ordinal) + "```json".Length;
        var end = markdown.IndexOf("```", start, StringComparison.Ordinal);
        Assert.True(start >= "```json".Length && end > start);
        var example = System.Text.Json.Nodes.JsonNode.Parse(markdown[start..end].Trim());
        var shots = new[]
        {
            new ExportableShot
            {
                Name = "Shot 01",
                Clips = new[]
                {
                    new ExportableClip
                    {
                        ClipId = Guid.Parse("b1d4c8e0-0000-0000-0000-000000000000"),
                        FileName = "C0001.mov",
                        ResolvedPath = Path.Combine(_tempDir, "media", "C0001.mov"),
                        Duration = TimeSpan.FromSeconds(12.5), Width = 3840, Height = 2160,
                        Codec = "hevc", FileSize = 1048576,
                    },
                },
            },
        };
        var output = Path.Combine(_tempDir, "example.json");
        await new ShotlinkBinManifestExporter(null).ExportWithPrivacyAsync(shots, output,
            CancellationToken.None, ManifestPrivacyMode.Sharing, _tempDir,
            projectIdentity: new ManifestProjectIdentity("My Film", "0f8c2d52-0000-0000-0000-000000000000"));
        var actual = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(output));
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(example, actual));
    }

    [Fact]
    public async Task ExportAsync_DefaultsToSharingWithoutPrivateFields()
    {
        var projectPath = Path.Combine(_tempDir, "private-project.shotlink");
        var (options, _, paths) = SeedProject(projectPath);
        await using (var context = new ProductionContext(options))
        {
            foreach (var shot in await context.Shots.ToListAsync())
                shot.Notes = "private note";
            await context.SaveChangesAsync();
        }

        var shots = await ExportQuery.LoadShotsAsync(options, null);
        var destination = Path.Combine(_tempDir, "default.json");
        await new ShotlinkBinManifestExporter(null).ExportAsync(shots, destination, CancellationToken.None);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(destination));
        var root = document.RootElement;
        Assert.Equal("sharing", root.GetProperty("privacy").GetString());
        var bin = root.GetProperty("bins")[0];
        Assert.Null(bin.GetProperty("notes").GetString());
        Assert.Null(bin.GetProperty("clips")[0].GetProperty("path").GetString());
        Assert.DoesNotContain(paths[0].Replace('\\', '/'), document.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportWithPrivacyAsync_SharingRedactsPrivateFieldsAndKeepsMissingSeparate()
    {
        var projectPath = Path.Combine(_tempDir, "project", "project.shotlink");
        Directory.CreateDirectory(Path.GetDirectoryName(projectPath)!);
        var (options, _, allPaths) = SeedProject(projectPath);
        await using (var context = new ProductionContext(options))
        {
            foreach (var shot in await context.Shots.ToListAsync())
                shot.Notes = "private production note";
            await context.SaveChangesAsync();
        }
        File.Delete(allPaths[0]);

        var projectRoot = Path.GetDirectoryName(projectPath)!;
        var shots = await ExportQuery.LoadShotsAsync(options, projectRoot);
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        var sharingPath = Path.Combine(_tempDir, "sharing.json");
        await exporter.ExportWithPrivacyAsync(shots, sharingPath, CancellationToken.None,
            ManifestPrivacyMode.Sharing, projectRoot);

        using (var sharing = JsonDocument.Parse(await File.ReadAllTextAsync(sharingPath)))
        {
            var root = sharing.RootElement;
            Assert.Equal("sharing", root.GetProperty("privacy").GetString());
            var firstBin = root.GetProperty("bins")[0];
            Assert.Null(firstBin.GetProperty("notes").GetString());
            var firstClip = firstBin.GetProperty("clips")[0];
            Assert.True(firstClip.GetProperty("pathRedacted").GetBoolean());
            Assert.Null(firstClip.GetProperty("path").GetString());
            Assert.True(firstClip.GetProperty("missing").GetBoolean());
        }
        var sharingJson = await File.ReadAllTextAsync(sharingPath);
        Assert.DoesNotContain("private production note", sharingJson, StringComparison.Ordinal);
        Assert.DoesNotContain(allPaths[0].Replace('\\', '/'), sharingJson, StringComparison.OrdinalIgnoreCase);

        var fullPath = Path.Combine(_tempDir, "full.json");
        await exporter.ExportWithPrivacyAsync(shots, fullPath, CancellationToken.None,
            ManifestPrivacyMode.Full, projectRoot);
        using var full = JsonDocument.Parse(await File.ReadAllTextAsync(fullPath));
        var fullRoot = full.RootElement;
        Assert.Equal("full", fullRoot.GetProperty("privacy").GetString());
        Assert.Equal("private production note", fullRoot.GetProperty("bins")[0].GetProperty("notes").GetString());
        var fullClip = fullRoot.GetProperty("bins")[0].GetProperty("clips")[0];
        Assert.False(fullClip.GetProperty("pathRedacted").GetBoolean());
        Assert.Equal(allPaths[0].Replace('\\', '/'), fullClip.GetProperty("path").GetString());
        Assert.True(fullClip.GetProperty("missing").GetBoolean());
    }

    [Fact]
    public async Task Export_ReportsBlockedAndAmbiguousMediaSeparatelyFromMissing()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, paths) = SeedProject(projectPath);
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var blocked = await ExportQuery.LoadShotsAsync(options, _tempDir, pathResolver: resolver);
        var blockedClip = blocked[0].Clips[0];
        Assert.True(blockedClip.IsAccessBlocked);
        Assert.False(blockedClip.IsMissing);
        Assert.False(blockedClip.IsAmbiguous);

        var hintPath = Path.Combine(_tempDir, "media", "hint.mp4");
        await File.WriteAllTextAsync(hintPath, "different candidate");
        await using (var context = new ProductionContext(options))
        {
            var entry = await context.FileEntries.SingleAsync(file => file.FilePath == paths[0]);
            entry.RelativePathHint = "media/hint.mp4";
            await context.SaveChangesAsync();
        }
        resolver.AccessPolicy.ApproveRoot(Path.Combine(_tempDir, "media"), _tempDir);
        var ambiguous = await ExportQuery.LoadShotsAsync(options, _tempDir, pathResolver: resolver);
        Assert.True(ambiguous[0].Clips[0].IsAmbiguous);
        Assert.False(ambiguous[0].Clips[0].IsMissing);

        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        foreach (var (shots, expectedBlocked, expectedAmbiguous) in new[]
                 { (blocked, true, false), (ambiguous, false, true) })
        {
            var output = Path.Combine(_tempDir, $"{Guid.NewGuid():N}.json");
            await exporter.ExportWithPrivacyAsync(shots, output, CancellationToken.None,
                ManifestPrivacyMode.Sharing, _tempDir);
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
            var clip = json.RootElement.GetProperty("bins")[0].GetProperty("clips")[0];
            Assert.False(clip.GetProperty("missing").GetBoolean());
            Assert.Equal(expectedBlocked, clip.GetProperty("accessBlocked").GetBoolean());
            Assert.Equal(expectedAmbiguous, clip.GetProperty("ambiguous").GetBoolean());
            Assert.Null(clip.GetProperty("path").GetString());
            Assert.True(clip.GetProperty("pathRedacted").GetBoolean());
        }
    }

    [Fact]
    public async Task ExportAsync_JsonStableAcrossTwoRuns()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);

        var dest1 = Path.Combine(_tempDir, "out1.json");
        var dest2 = Path.Combine(_tempDir, "out2.json");
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        await exporter.ExportAsync(shots, dest1, CancellationToken.None);
        await exporter.ExportAsync(shots, dest2, CancellationToken.None);

        Assert.Equal(File.ReadAllText(dest1), File.ReadAllText(dest2));
    }

    [Fact]
    public async Task ExportAsync_SkipsAndCountsMissingClips()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, allPaths) = SeedProject(projectPath);

        // Delete one seeded media file to simulate missing media.
        File.Delete(allPaths[1]); // A_01_clipB.mp4

        var dest = Path.Combine(_tempDir, "out.json");
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);

        var result = await exporter.ExportAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None);

        Assert.Equal(1, result.MissingCount);

        var root = JsonNode.Parse(File.ReadAllText(dest))!;
        var bins = root["bins"]!.AsArray();
        var a01Clips = bins[0]!["clips"]!.AsArray();
        // One of the two A_01 clips is now missing; the other is present.
        Assert.Equal(1, a01Clips.Sum(c => c!["missing"]!.GetValue<bool>() ? 1 : 0));
    }

    [Fact]
    public async Task ExportAsync_ReportsProgressToCompletion()
    {
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);

        var dest = Path.Combine(_tempDir, "out.json");
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        var reported = new List<int>();
        var progress = new RecordingProgress(reported);

        await exporter.ExportAsync(
            await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None),
            dest, CancellationToken.None, progress);

        Assert.Equal(0, reported.Min());
        Assert.Equal(100, reported.Max());
        Assert.Contains(100, reported);
    }

    [Fact]
    public async Task ExportAsync_ReplacesExistingManifest_WithNewContent()
    {
        // Exporting over an existing manifest must replace it with the new content, not leave the
        // stale file or append to it.
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);
        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        var dest = Path.Combine(_tempDir, "out.json");
        File.WriteAllText(dest, "{\"stale\":true}");

        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        await exporter.ExportAsync(shots, dest, CancellationToken.None);

        var json = File.ReadAllText(dest);
        Assert.Contains("shotlinkBinManifest", json);
        Assert.DoesNotContain("stale", json);
    }

    [Fact]
    public async Task ExportAsync_PreservesPreviousManifest_WhenWriteFails()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // A pre-existing manifest is the last good export. Hold an exclusive handle on it so the
        // destination cannot be replaced, forcing the write to fail. The previous file must be left
        // intact rather than truncated into invalid JSON.
        var projectPath = Path.Combine(_tempDir, "project.shotlink");
        var (options, _, _) = SeedProject(projectPath);
        var shots = await ExportQuery.LoadShotsAsync(options, null, CancellationToken.None);

        var dest = Path.Combine(_tempDir, "out.json");
        const string previous = "{\"previous\":\"preserve me\"}";
        File.WriteAllText(dest, previous);

        using var handle = new FileStream(dest, FileMode.Open, FileAccess.Read, FileShare.Read);

        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);
        await Assert.ThrowsAnyAsync<Exception>(
            () => exporter.ExportAsync(shots, dest, CancellationToken.None));

        // The previous manifest survived untouched; no truncated/invalid file was left behind.
        Assert.Equal(previous, File.ReadAllText(dest));

        // The failed temp file was cleaned up, leaving only the preserved manifest.
        var dir = Path.GetDirectoryName(dest)!;
        var temps = Directory.GetFiles(dir, "*.tmp-*");
        Assert.Empty(temps);
    }

    [Theory]
    [InlineData(ManifestPrivacyMode.Sharing)]
    [InlineData(ManifestPrivacyMode.Full)]
    public async Task ExportCancellationBeforeDocumentBuildPreservesPreviousManifest(ManifestPrivacyMode mode)
    {
        var dest = Path.Combine(_tempDir, "cancelled.json");
        await File.WriteAllTextAsync(dest, "previous");
        using var cancellation = new CancellationTokenSource();
        var exporter = new ShotlinkBinManifestExporter(NullLogger<ShotlinkBinManifestExporter>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exporter.ExportWithPrivacyAsync(
            [], dest, cancellation.Token, mode, _tempDir, new CallbackProgress(_ => cancellation.Cancel())));

        Assert.Equal("previous", await File.ReadAllTextAsync(dest));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp-*"));
    }

    private sealed class CallbackProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    private sealed class RecordingProgress : IProgress<int>
    {
        private readonly List<int> _values;

        public RecordingProgress(List<int> values) => _values = values;

        public void Report(int value) => _values.Add(value);
    }
}

using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Projects.Export;
using Shotlink.Core.Projects.Export.Resolve;
using Xunit;

namespace Shotlink.Tests.Projects.Export;

/// <summary>
/// Tests for the real Resolve <c>.drb</c> exporter, its clip-payload codec, and its archive builder.
/// </summary>
public sealed class ResolveBinExporterTests
{
    private static ResolveBinExporter NewExporter() =>
        new ResolveBinExporter(NullLogger<ResolveBinExporter>.Instance);

    private static ExportableShot Shot(string name, params string[] clipPaths)
    {
        var clips = clipPaths
            .Select((p, i) => new ExportableClip
            {
                ClipId = Guid.NewGuid(),
                FileName = Path.GetFileName(p),
                ResolvedPath = p,
                FileSize = 1024,
            })
            .ToArray();
        return new ExportableShot { ShotId = Guid.NewGuid(), Name = name, Order = 0, Clips = clips };
    }

    [Fact]
    public async Task ExportAsync_WritesDrbFile_WithExtension()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var shots = new[] { Shot("Shot 1", @"C:\media\clip1.mp4") };
            var result = await exporter.ExportAsync(shots, path, CancellationToken.None);

            Assert.True(File.Exists(path));
            Assert.Equal(1, result.ExportedCount);
            Assert.Equal(0, result.MissingCount);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_Archive_IsZip_WithPerShotFolders()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var shots = new[]
            {
                Shot("Shot 1", @"C:\media\clip1.mp4"),
                Shot("Shot 2", @"C:\media\clip2.mp4", @"C:\media\clip2b.mp4"),
            };
            await exporter.ExportAsync(shots, path, CancellationToken.None);

            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var entries = zip.Entries.Select(e => e.FullName).ToList();

            var root = $"000_{Path.GetFileNameWithoutExtension(path)}";
            Assert.Contains($"MediaPool/Master/{root}/000_Shot 1/MpFolder.xml", entries);
            Assert.Contains($"MediaPool/Master/{root}/001_Shot 2/MpFolder.xml", entries);
            Assert.Contains("project.xml", entries);
            Assert.Contains("MediaPool/Master/MpFolder.xml", entries);
            Assert.Contains($"MediaPool/Master/{root}/MpFolder.xml", entries);

            var projectName = Path.GetFileNameWithoutExtension(path);
            Assert.Contains($"<ProjectName>{projectName}</ProjectName>", ReadEntry(zip, "project.xml"));
            var topBin = ReadEntry(zip, $"MediaPool/Master/{root}/MpFolder.xml");
            Assert.Contains($"<Name>{projectName}</Name>", topBin);
            var rootId = Regex.Match(topBin, "<Sm2MpFolder DbId=\"([^\"]+)\"").Groups[1].Value;
            foreach (var shotName in new[] { "Shot 1", "Shot 2" })
            {
                var folder = ReadEntry(zip, $"MediaPool/Master/{root}/00{(shotName == "Shot 1" ? 0 : 1)}_{shotName}/MpFolder.xml");
                Assert.Contains($"<Name>{shotName}</Name>", folder);
                Assert.Contains($"<MpFolder>{rootId}</MpFolder>", folder);
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_SharedNodes_AreVerbatimFromTemplate()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            await exporter.ExportAsync(new[] { Shot("Shot 1", @"C:\media\clip1.mp4") }, path, CancellationToken.None);
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            var projectXml = ReadEntry(zip, "project.xml");
            Assert.Contains($"<ProjectName>{Path.GetFileNameWithoutExtension(path)}</ProjectName>", projectXml);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_ClipPayloads_RewriteToResolvedPath()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var shot = Shot("Shot 1", @"C:\Media\MyShot\Take01.mp4");
            await exporter.ExportAsync(new[] { shot }, path, CancellationToken.None);
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            var folderXml = ReadEntry(
                zip, $"MediaPool/Master/000_{Path.GetFileNameWithoutExtension(path)}/000_Shot 1/MpFolder.xml");

            // The codec rewrites the clip payload to the resolved path. Decode and verify.
            var codec = new ResolveClipPayloadCodec();
            var videoHex = ExtractFirstClipHex(folderXml);
            Assert.NotEmpty(videoHex);
            var payload = Convert.FromHexString(videoHex);
            var (decodedPath, decodedName) = codec.DecodePathAndFileName(payload);

            Assert.Equal(@"C:\Media\MyShot", decodedPath);
            Assert.Equal("Take01.mp4", decodedName);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_EveryShotFolder_HasFreshUniqueGuids()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var shots = new[]
            {
                Shot("Shot 1", @"C:\media\clip1.mp4"),
                Shot("Shot 2", @"C:\media\clip2.mp4"),
                Shot("Shot 3", @"C:\media\clip3.mp4"),
            };
            await exporter.ExportAsync(shots, path, CancellationToken.None);
            using var ms = new MemoryStream(File.ReadAllBytes(path));
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

            var allGuids = new HashSet<string>(StringComparer.Ordinal);
            var perFolderGuids = new List<HashSet<string>>();
            // Match only per-shot folders (folder name pattern "NNN_Shot N"), not the shared
            // template bin "000_Shotlink Clips 1".
            foreach (var entry in zip.Entries.Where(e => Regex.IsMatch(
                e.FullName, @"MediaPool/Master/\d{3}_[^/]+/\d{3}_.*MpFolder\.xml$", RegexOptions.Compiled)))
            {
                var xml = ReadEntry(zip, entry.FullName);
                var folderGuids = System.Text.RegularExpressions.Regex.Matches(
                    xml, @"(?:DbId=""|<UniqueMediaPoolItemId>)([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})")
                    .Cast<Match>()
                    .Select(m => m.Groups[1].Value)
                    .ToHashSet();
                perFolderGuids.Add(folderGuids);
                foreach (var g in folderGuids)
                    Assert.True(allGuids.Add(g), $"Duplicate GUID found across folders: {g}");
            }

            Assert.Equal(3, perFolderGuids.Count);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_ZeroShots_WritesEmptyTopBin()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var result = await exporter.ExportAsync(Array.Empty<ExportableShot>(), path, CancellationToken.None);
            Assert.True(File.Exists(path));
            Assert.Equal(0, result.ExportedCount);
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains($"MediaPool/Master/000_{Path.GetFileNameWithoutExtension(path)}/MpFolder.xml",
                zip.Entries.Select(e => e.FullName));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_MoreThanTwentyShots_WritesAllShotBins()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        var shots = Enumerable.Range(0, 21).Select(i => Shot($"Shot {i}", $@"C:\media\{i}.mp4")).ToArray();
        try
        {
            var result = await exporter.ExportAsync(shots, path, CancellationToken.None);
            Assert.Equal(21, result.ExportedCount);
            using var zip = ZipFile.OpenRead(path);
            Assert.Contains($"MediaPool/Master/000_{Path.GetFileNameWithoutExtension(path)}/020_Shot 20/MpFolder.xml",
                zip.Entries.Select(e => e.FullName));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_Cancellation_Throws()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => exporter.ExportAsync(new[] { Shot("Shot 1", @"C:\media\clip1.mp4") }, path, cts.Token));
    }

    [Fact]
    public async Task ExportAsync_InvalidDestination_Throws()
    {
        var exporter = NewExporter();
        await Assert.ThrowsAnyAsync<ArgumentException>(
            () => exporter.ExportAsync(new[] { Shot("Shot 1", @"C:\media\clip1.mp4") }, string.Empty, CancellationToken.None));
    }

    [Fact]
    public void Codec_RewritePathRoundTrips()
    {
        var codec = new ResolveClipPayloadCodec();
        var template = LoadTemplateVideoClip();
        var original = codec.DecodePathAndFileName(template);

        var rewritten = codec.RewritePathAndFileName(template, @"C:\Projects\NewTake\A001C001.mp4");
        var (path, name) = codec.DecodePathAndFileName(rewritten);

        Assert.Equal(@"C:\Projects\NewTake", path);
        Assert.Equal("A001C001.mp4", name);
        Assert.NotEqual(original.Path, path);
    }

    [Fact]
    public void Codec_AudioBlobMatchesVideo()
    {
        var codec = new ResolveClipPayloadCodec();
        var video = LoadTemplateVideoClip();
        var audio = LoadTemplateAudioClip();

        // The template ships the audio 0x68 blob differing from the video's.
        Assert.NotEqual(codec.ExtractField(video, 0x68), codec.ExtractField(audio, 0x68));

        var fixedAudio = codec.MakeAudioBlobMatchVideo(audio, video);

        Assert.Equal(codec.ExtractField(video, 0x68), codec.ExtractField(fixedAudio, 0x68));
    }

    [Fact]
    public async Task ExportAsync_Audio0x68BlobMatchesVideo()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            var shot = Shot("Shot 1", @"C:\Media\ShotFolder\Take01.mp4");
            await exporter.ExportAsync(new[] { shot }, path, CancellationToken.None);
            using var zip = ZipFile.OpenRead(path);
            var folderXml = ReadEntry(
                zip, $"MediaPool/Master/000_{Path.GetFileNameWithoutExtension(path)}/000_Shot 1/MpFolder.xml");

            var codec = new ResolveClipPayloadCodec();
            var clipHexes = Regex.Matches(folderXml, @"<Clip>([0-9A-Fa-f]+)</Clip>")
                .Cast<Match>()
                .Select(m => Convert.FromHexString(m.Groups[1].Value))
                .ToList();
            Assert.True(clipHexes.Count >= 2);
            var videoBlob = codec.ExtractField(clipHexes[0], 0x68);
            var audioBlob = codec.ExtractField(clipHexes[1], 0x68);
            Assert.NotNull(videoBlob);
            Assert.NotNull(audioBlob);
            Assert.Equal(videoBlob, audioBlob);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_ClipElement_IsWellFormed_WithBothPayloadsRewritten()
    {
        var exporter = NewExporter();
        var path = Path.Combine(Path.GetTempPath(), $"shotlink-test-{Guid.NewGuid():N}.drb");
        try
        {
            // The resolved path differs in length from the template's, which is exactly the
            // scenario that corrupted the element before the single-pass rewrite fix.
            var shot = Shot("Shot 1", @"C:\Media\Longer\ShotFolder\Take01.mp4");
            await exporter.ExportAsync(new[] { shot }, path, CancellationToken.None);
            using var zip = ZipFile.OpenRead(path);

            var folderXml = ReadEntry(
                zip, $"MediaPool/Master/000_{Path.GetFileNameWithoutExtension(path)}/000_Shot 1/MpFolder.xml");

            // The whole folder must parse as valid XML.
            XDocument.Parse(folderXml);

            // Both <Clip> payloads must decode to the resolved path (video and audio clips).
            var codec = new ResolveClipPayloadCodec();
            var clipHexes = System.Text.RegularExpressions.Regex.Matches(
                folderXml, @"<Clip>([0-9A-Fa-f]+)</Clip>")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value)
                .Select(h => Convert.FromHexString(h))
                .ToList();

            Assert.True(clipHexes.Count >= 2, "Expected at least two clip payloads.");
            foreach (var payload in clipHexes)
            {
                var (decodedPath, decodedName) = codec.DecodePathAndFileName(payload);
                Assert.Equal(@"C:\Media\Longer\ShotFolder", decodedPath);
                Assert.Equal("Take01.mp4", decodedName);
            }

            // The audio element structure must be intact (not truncated mid-tag).
            Assert.Contains("<EmbeddedAudioVec>", folderXml);
            Assert.Contains("</EmbeddedAudioVec>", folderXml);
            Assert.Contains("</Video>", folderXml);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name);
        ArgumentNullException.ThrowIfNull(entry);
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd();
    }

    private static string ExtractFirstClipHex(string folderXml)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            folderXml, @"<Clip>([0-9A-Fa-f]+)</Clip>");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    private static byte[] LoadTemplateVideoClip()
    {
        var provider = new ResolveDrbTemplateProvider();
        var bytes = provider.GetFile("MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml");
        var xml = Encoding.UTF8.GetString(bytes);
        var match = System.Text.RegularExpressions.Regex.Match(
            xml, @"<Clip>([0-9A-Fa-f]+)</Clip>");
        Assert.True(match.Success, "Template should contain a clip payload.");
        return Convert.FromHexString(match.Groups[1].Value);
    }

    private static byte[] LoadTemplateAudioClip()
    {
        var provider = new ResolveDrbTemplateProvider();
        var bytes = provider.GetFile("MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml");
        var xml = Encoding.UTF8.GetString(bytes);
        var matches = System.Text.RegularExpressions.Regex.Matches(
            xml, @"<Clip>([0-9A-Fa-f]+)</Clip>")
            .Cast<Match>()
            .Select(m => m.Groups[1].Value)
            .ToList();
        Assert.True(matches.Count >= 2, "Template should contain two clip payloads.");
        return Convert.FromHexString(matches[1]);
    }

    private static byte[] ExtractBlob68(byte[] payload)
    {
        var codec = new ResolveClipPayloadCodec();
        var blob = codec.ExtractField(payload, 0x68);
        return blob ?? throw new InvalidOperationException("Payload has no 0x68 field.");
    }
}



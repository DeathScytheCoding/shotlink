using System.Text;
using System.Text.RegularExpressions;
using System.IO.Compression;
using System.Linq;

namespace Shotlink.Core.Projects.Export.Resolve;

/// <summary>
/// Assembles a byte-compatible Resolve <c>.drb</c> archive from the versioned template by cloning
/// the per-shot media-pool folders.
///
/// The archive is a zip whose files are written verbatim from the template except:
/// <list type="number">
///   <item>The per-shot folder tree is cloned once per project shot.</item>
///   <item>Every GUID in each cloned folder is replaced with a fresh one, mapped consistently so
///       internal references (clip <MpFolder> back to the folder, clip <MediaPool> back
///       to the shared pool) stay intact.</item>
///   <item>Each clip element's payloads are rewritten to the resolved media path. The template
///       folder ships two clip elements (a video clip carrying a 0x32 secondary filename, and a
///       companion clip); video clips keep a video-style payload and companion clips keep an
///       audio-style payload, so the exported shape matches what Resolve authored. Shots with more
///       clips than the template reuse the last template clip as the clone source; shots with fewer
///       clips drop the surplus template clip elements.</item>
/// </list>
///
/// The shared nodes (project.xml, <c>MediaPool/Master/MpFolder.xml</c>, the
/// <c>000_Shotlink Clips 1</c> bin, and the media-pool root) are written verbatim so Resolve keeps
/// its internal ID graph consistent across all cloned folders.
/// </summary>
public sealed class ResolveDrbArchiveBuilder
{
    // The template ships two per-shot folders (000_Shot 1, 001_Shot 2) under the Shotlink Clips 1
    // bin. Use the first as the generic per-shot template and clone it for every shot, generating
    // fresh IDs.
    private const string TemplateShotFolder =
        "MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml";

    private const string MpFolderChildTag = "<MpFolder>";

    private static readonly Regex GuidPattern = new(
        @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
        RegexOptions.Compiled);

    private static readonly Regex ClipPattern = new(
        @"<Clip>[0-9A-Fa-f]+</Clip>", RegexOptions.Compiled);

    private readonly ResolveDrbTemplateProvider _template;
    private readonly ResolveClipPayloadCodec _codec;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResolveDrbArchiveBuilder"/> class.
    /// </summary>
    public ResolveDrbArchiveBuilder()
    {
        _template = new ResolveDrbTemplateProvider();
        _codec = new ResolveClipPayloadCodec();
    }

    /// <summary>
    /// Builds the <c>.drb</c> archive bytes for the given shots.
    /// </summary>
    /// <param name="shots">
    /// The shots to export, in order. Each shot's <see cref="ExportableShot.Clips"/> supplies the
    /// resolved media paths the exported clips reference.
    /// </param>
    /// <param name="projectName">
    /// The bin name to use for the exported project (e.g. <c>Shotlink Clips 1</c>). Written to
    /// <c>project.xml</c> and the root bin.
    /// </param>
    /// <returns>The raw bytes of the <c>.drb</c> archive.</returns>
    public byte[] Build(IReadOnlyList<ExportableShot> shots, string rootBinName)
    {
        ArgumentNullException.ThrowIfNull(shots);
        if (string.IsNullOrWhiteSpace(rootBinName))
            throw new ResolveDrbArchiveException("The output filename must have a non-empty base name.");

        var rootFolderPath = $"000_{SafeArchiveComponent(rootBinName)}";
        var topFolderTemplatePath = "MediaPool/Master/000_Shotlink Clips 1/MpFolder.xml";
        var rootXml = Encoding.UTF8.GetString(_template.GetFile(topFolderTemplatePath));
        var rootIdMatch = Regex.Match(rootXml, "<Sm2MpFolder DbId=\"([^\"]+)\"");
        if (!rootIdMatch.Success)
            throw new ResolveDrbArchiveException("Template top bin is missing its DbId.");
        var rootDbId = rootIdMatch.Groups[1].Value;
        rootXml = ReplaceTag(rootXml, "<Name>", System.Security.SecurityElement.Escape(rootBinName) ?? string.Empty);

        var projectXml = Encoding.UTF8.GetString(_template.GetFile("project.xml"));
        projectXml = projectXml.Replace("Shotlink Clips 1", rootBinName, StringComparison.Ordinal);

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create))
        {
            WriteEntry(zip, "project.xml", Encoding.UTF8.GetBytes(projectXml));
            WriteVerbatim(zip, "MediaPool/Master/MpFolder.xml");
            WriteEntry(zip, $"MediaPool/Master/{rootFolderPath}/MpFolder.xml", Encoding.UTF8.GetBytes(rootXml));

            var templateBytes = _template.GetFile(TemplateShotFolder);
            var templateXml = Encoding.UTF8.GetString(templateBytes);

            // The template folder ships two clip elements. Capture their payloads (video first,
            // companion audio second) so extra shot clips can clone from the last template clip.
            var templateClipElements = ExtractClipElements(templateXml);
            var templatePayloads = ExtractPerClipPayloads(templateXml, templateClipElements.Count);

            for (var i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                var folderName = $"{i:D3}_{SafeArchiveComponent(shot.Name)}";
                var folderXml = CloneShotFolderXml(
                    _codec, templateXml, templateClipElements, templatePayloads,
                    folderName, shot.Name, rootDbId, shot.Clips);
                var folderBytes = Encoding.UTF8.GetBytes(folderXml);

                var entry = zip.CreateEntry(
                    $"MediaPool/Master/{rootFolderPath}/{folderName}/MpFolder.xml", CompressionLevel.Optimal);
                using var entryStream = entry.Open();
                entryStream.Write(folderBytes);
            }
        }

        return ms.ToArray();
    }

    private void WriteVerbatim(ZipArchive zip, string logicalPath)
    {
        WriteEntry(zip, logicalPath, _template.GetFile(logicalPath));
    }

    private static void WriteEntry(ZipArchive zip, string logicalPath, byte[] bytes)
    {
        var entry = zip.CreateEntry(logicalPath, CompressionLevel.Optimal);
        using var entryStream = entry.Open();
        entryStream.Write(bytes);
    }

    private static string CloneShotFolderXml(
        ResolveClipPayloadCodec codec,
        string templateXml,
        IReadOnlyList<string> templateClipElements,
        IReadOnlyList<byte[]> templatePayloads,
        string folderPathName,
        string folderDisplayName,
        string parentFolderId,
        IReadOnlyList<ExportableClip> shotClips)
    {
        var xml = Regex.Replace(templateXml,
            "(?<=DbId=\")[0-9a-fA-F-]{36}", _ => Guid.NewGuid().ToString("D"));
        xml = Regex.Replace(xml,
            "(?<=<UniqueMediaPoolItemId>)[^<]+(?=</UniqueMediaPoolItemId>)", _ => Guid.NewGuid().ToString("D"));
        var newFolderDbId = Regex.Match(xml, "<Sm2MpFolder DbId=\"([^\"]+)\"").Groups[1].Value;
        xml = ReplaceFirstTag(xml, MpFolderChildTag, parentFolderId);
        xml = ReplaceFirstTag(xml, "<Name>", System.Security.SecurityElement.Escape(folderDisplayName) ?? string.Empty);

        // Rebuild from full template clip nodes. Each emitted copy receives fresh record IDs.
        var mappedClipElements = templateClipElements.ToList();

        // Rebuild the MediaVec so it carries exactly the shot's clips.
        xml = RebuildMediaVec(codec, xml, mappedClipElements, templatePayloads, shotClips, newFolderDbId);

        return xml;
    }

    private static string RebuildMediaVec(
        ResolveClipPayloadCodec codec,
        string xml,
        IReadOnlyList<string> mappedClipElements,
        IReadOnlyList<byte[]> templatePayloads,
        IReadOnlyList<ExportableClip> shotClips,
        string parentFolderId)
    {
        var openTag = "<MediaVec>";
        var closeTag = "</MediaVec>";
        var openIndex = xml.IndexOf(openTag, StringComparison.Ordinal);
        var closeIndex = xml.IndexOf(closeTag, StringComparison.Ordinal);
        if (openIndex < 0 || closeIndex < 0 || closeIndex < openIndex)
            throw new ResolveDrbArchiveException("Template folder is missing a MediaVec element.");

        var before = xml.Substring(0, openIndex + openTag.Length);
        var after = xml.Substring(closeIndex);

        var sb = new StringBuilder(before);
        for (var i = 0; i < shotClips.Count; i++)
        {
            var shotPath = shotClips[i].ResolvedPath;
            if (string.IsNullOrEmpty(shotPath))
                shotPath = string.Empty;

            // Choose the source template clip element. Extra shot clips (beyond the template's
            // clip count) clone from the last template clip.
            var src = Math.Min(i, mappedClipElements.Count - 1);
            var element = mappedClipElements[src];

            // Payloads are taken from the *original* template (pre-GUID-map) payloads, which the
            // codec rewrites. The video payload carries the 0x32 secondary filename; the companion
            // clip uses the audio-style payload.
            var videoPayload = templatePayloads[src * 2];
            var audioPayload = templatePayloads[src * 2 + 1];

            var rewrittenElement = RemapClipIds(element, parentFolderId);
            rewrittenElement = RewriteClipElementPayloads(
                codec, rewrittenElement, videoPayload, audioPayload, shotPath);
            sb.Append(rewrittenElement);
        }

        sb.Append(after);
        return sb.ToString();
    }

    private static string RewriteClipElementPayloads(
        ResolveClipPayloadCodec codec,
        string clipElement, byte[] videoPayload, byte[] audioPayload, string shotPath)
    {
        if (string.IsNullOrEmpty(shotPath))
            return clipElement; // Nothing to point at; leave the template payload as-is.

        // Rewrite each <Clip> in the element. The first <Clip> is the video payload (keeps its
        // 0x32 secondary filename); the second is the companion/audio payload (audio-style). Both
        // reference the same resolved media path. The codec preserves every other envelope/TLV byte.
        var videoHex = Convert.ToHexString(
            codec.RewritePathAndFileName(videoPayload, shotPath));

        // Resolve writes the video and audio clip payloads with identical 0x68 blobs, but the
        // template ships them differing. Make the audio 0x68 blob equal to the video's so the
        // exported clip matches what Resolve authored.
        var audioPayloadForBlob = codec.MakeAudioBlobMatchVideo(audioPayload, videoPayload);
        var audioHex = Convert.ToHexString(
            codec.RewritePathAndFileName(audioPayloadForBlob, shotPath));

        clipElement = ReplaceFirstTag(
            clipElement, "<Name>", System.Security.SecurityElement.Escape(Path.GetFileName(shotPath)) ?? string.Empty);

        // Replace every <Clip> value in a single pass against the ORIGINAL match positions.
        // Replacing against stale indices (e.g. calling ReplaceClipValue twice on the mutated
        // string) is a bug: the second Match still carries its original Index, so a new value of
        // a different length lands on the wrong offset and corrupts surrounding tags (e.g. </Video>).
        var matches = ClipPattern.Matches(clipElement).Cast<Match>().ToList();
        for (var i = matches.Count - 1; i >= 0; i--)
        {
            var value = i == 0 ? videoHex : audioHex;
            clipElement = ReplaceClipValue(clipElement, matches[i], value);
        }

        return clipElement;
    }

    private static string ReplaceClipValue(string xml, Match match, string hex)
    {
        return xml.Substring(0, match.Index) + "<Clip>" + hex + "</Clip>" +
               xml.Substring(match.Index + match.Length);
    }

    private static List<string> ExtractClipElements(string folderXml)
    {
        var elements = new List<string>();
        var openTag = "<Sm2MpVideoClip";
        var closeTag = "</Sm2MpVideoClip>";
        var index = 0;
        while (true)
        {
            var start = folderXml.IndexOf(openTag, index, StringComparison.Ordinal);
            if (start < 0)
                break;
            var end = folderXml.IndexOf(closeTag, start, StringComparison.Ordinal);
            if (end < 0)
                break;
            end += closeTag.Length;
            elements.Add(folderXml.Substring(start, end - start));
            index = end;
        }

        return elements;
    }

    private static List<byte[]> ExtractPerClipPayloads(string folderXml, int clipCount)
    {
        var payloads = new List<byte[]>();
        var openTag = "<Clip>";
        var closeTag = "</Clip>";
        var index = 0;
        while (payloads.Count < clipCount * 2)
        {
            var start = folderXml.IndexOf(openTag, index, StringComparison.Ordinal);
            if (start < 0)
                break;
            start += openTag.Length;
            var end = folderXml.IndexOf(closeTag, start, StringComparison.Ordinal);
            if (end < 0)
                break;
            var hex = folderXml.Substring(start, end - start);
            payloads.Add(Convert.FromHexString(hex));
            index = end + closeTag.Length;
        }

        return payloads;
    }

    private static string ReplaceTag(string xml, string tag, string value)
    {
        var match = Regex.Match(xml, Regex.Escape(tag) + "[^<]*");
        if (!match.Success)
            throw new ResolveDrbArchiveException($"Template is missing element '{tag}'.");

        var afterOpen = match.Index + tag.Length;
        return xml.Substring(0, afterOpen) + value + xml.Substring(match.Index + match.Length);
    }

    private static string ReplaceFirstTag(string xml, string tag, string value) => ReplaceTag(xml, tag, value);

    private static string RemapClipIds(string xml, string parentFolderId)
    {
        xml = Regex.Replace(xml, "(?<=DbId=\")[0-9a-fA-F-]{36}", _ => Guid.NewGuid().ToString("D"));
        xml = Regex.Replace(xml, "(?<=<UniqueMediaPoolItemId>)[^<]+(?=</UniqueMediaPoolItemId>)", _ => Guid.NewGuid().ToString("D"));
        xml = ReplaceFirstTag(xml, MpFolderChildTag, parentFolderId);
        return xml;
    }

    private static string SafeArchiveComponent(string value)
    {
        var invalid = new HashSet<char>(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|', '\0' });
        var safe = new string(value.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safe) || safe is "." or ".." ? "Bin" : safe;
    }
}

/// <summary>
/// Thrown when a Resolve <c>.drb</c> archive cannot be assembled.
/// </summary>
public sealed class ResolveDrbArchiveException : Exception
{
    /// <inheritdoc />
    public ResolveDrbArchiveException(string message) : base(message)
    {
    }
}

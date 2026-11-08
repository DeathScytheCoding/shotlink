using System.Resources;
using System.IO.Compression;

namespace Shotlink.Core.Projects.Export.Resolve;

/// <summary>
/// Supplies the versioned Resolve 21.1.1 <c>.drb</c> template as an in-memory directory of raw
/// bytes, ready to be written verbatim into a zip archive.
///
/// The template is a resolved, empty Resolve project authored as Resolve <c>21.1.1.0010</c>. It
/// contains exactly one media-pool bin (<c>Shotlink Clips 1</c>) with two per-shot folders
/// (<c>000_Shot 1</c>, <c>001_Shot 2</c>). The exporter clones the first per-shot folder for every
/// project shot and rewrites the clip payload to the real media path.
///
/// The template is embedded in the Core assembly as a single <c>.drb</c> resource (which is itself
/// a zip). This provider decompresses it in memory and exposes each file's raw bytes by its
/// forward-slash logical path so the builder can write them without touching disk.
/// </summary>
public sealed class ResolveDrbTemplateProvider
{
    private const string ResourceName =
        "Shotlink.Core.Resources.Resolve.21.1.1.ShotlinkTemplate.drb";

    // The embedded template ships exactly five entries: the shared project root, the shared media
    // pool root, the top-level "Shotlink Clips 1" bin, and two per-shot folders (000_Shot 1,
    // 001_Shot 2). The archive builder clones the first per-shot folder for every project shot, so
    // only these two shot folders need to be present in the template.
    private static readonly string[] KnownPaths =
    {
        "project.xml",
        "MediaPool/Master/MpFolder.xml",
        "MediaPool/Master/000_Shotlink Clips 1/MpFolder.xml",
        "MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml",
        "MediaPool/Master/000_Shotlink Clips 1/001_Shot 2/MpFolder.xml",
    };

    private readonly Dictionary<string, byte[]> _files;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResolveDrbTemplateProvider"/> class, decompressing
    /// the embedded template in memory.
    /// </summary>
    /// <exception cref="ResolveDrbTemplateException">
    /// The embedded resource is missing, unreadable, or does not contain all expected entries.
    /// </exception>
    public ResolveDrbTemplateProvider()
    {
        var assembly = typeof(ResolveDrbTemplateProvider).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new ResolveDrbTemplateException(
                $"Embedded template resource '{ResourceName}' was not found.");

        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            foreach (var entry in KnownPaths)
            {
                var item = zip.GetEntry(entry);
                if (item is null)
                    throw new ResolveDrbTemplateException(
                        $"Template archive is missing expected entry '{entry}'.");

                using var entryStream = item.Open();
                using var ms = new MemoryStream();
                entryStream.CopyTo(ms);
                files[entry] = ms.ToArray();
            }
        }
        catch (Exception ex) when (!(ex is ResolveDrbTemplateException))
        {
            throw new ResolveDrbTemplateException(
                "Failed to decompress the embedded Resolve .drb template.", ex);
        }

        _files = files;
    }

    /// <summary>
    /// Gets the raw bytes for a template file.
    /// </summary>
    /// <param name="logicalPath">The forward-slash logical path of the entry (e.g.
    /// <c>MediaPool/Master/000_Shot 1/MpFolder.xml</c>).</param>
    /// <returns>The file's raw bytes.</returns>
    /// <exception cref="ResolveDrbTemplateException">The path is not part of the template.</exception>
    public byte[] GetFile(string logicalPath)
    {
        if (logicalPath is null)
            throw new ArgumentNullException(nameof(logicalPath));

        var normalized = logicalPath.Replace('\\', '/');
        if (_files.TryGetValue(normalized, out var bytes))
            return bytes;

        throw new ResolveDrbTemplateException(
            $"Template entry '{normalized}' is not part of the Resolve .drb template.");
    }

    /// <summary>
    /// Gets all known template entry paths.
    /// </summary>
    public IEnumerable<string> Paths => _files.Keys.ToArray();
}

/// <summary>
/// Thrown when the embedded Resolve <c>.drb</c> template cannot be loaded or is incomplete.
/// </summary>
public sealed class ResolveDrbTemplateException : Exception
{
    /// <inheritdoc />
    public ResolveDrbTemplateException(string message) : base(message)
    {
    }

    /// <inheritdoc />
    public ResolveDrbTemplateException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

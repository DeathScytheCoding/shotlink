using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;

namespace Shotlink.Desktop;

/// <summary>
/// Resolves a Link-clip <see cref="FileEntry"/> (plus the active project root) to an absolute media
/// path via the shared <see cref="PathResolver"/>.
///
/// This is a Desktop-only service: it keeps the player's path logic near the coordinator and avoids
/// adding any DB concern to <see cref="Shotlink.Core"/>. The <paramref name="file"/> travels fully
/// loaded from the folder browser (path, relative hint, availability), so the resolver resolves it
/// directly rather than reloading — reloading from the DB could return a stale relative hint.
/// Mirrors the resolution pattern used by <see cref="Shotlink.Core.ViewModels.TransferPaneViewModel"/>.
/// </summary>
public sealed class VideoMediaResolver
{
    private readonly PathResolver _pathResolver;
    private readonly ILogger<VideoMediaResolver> _logger;

    public VideoMediaResolver(
        PathResolver pathResolver,
        ILogger<VideoMediaResolver>? logger = null)
    {
        _pathResolver = pathResolver;
        _logger = logger ?? NullLogger<VideoMediaResolver>.Instance;
    }

    /// <summary>
    /// Resolves the media path for <paramref name="file"/> relative to <paramref name="projectRoot"/>.
    ///
    /// Returns <c>null</c> when <paramref name="file"/> is null (the player should be idle, FR-4) or
    /// when the entry is marked unavailable (FR-5). Otherwise resolves the absolute path and reports
    /// whether it exists so the caller can surface a "missing/invalid" message (FR-5).
    /// </summary>
    public PathResolution? Resolve(FileEntry? file, string? projectRoot, CancellationToken cancellationToken = default)
    {
        if (file is null)
            return null; // idle: no clip selected

        if (file.IsUnavailable)
            return new PathResolution(file.FilePath, false); // unavailable (FR-5)

        try
        {
            var absolute = _pathResolver.ResolveToAbsolute(file, projectRoot);
            return new PathResolution(absolute, File.Exists(absolute));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to resolve media for file {FileId}.", file.Id);
            // Fall back to the stored absolute path so the caller can still attempt (and fail gracefully).
            return new PathResolution(file.FilePath, File.Exists(file.FilePath));
        }
    }
}

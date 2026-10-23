using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>
/// Outcome of resolving a <see cref="FileEntry"/>'s stored path to a filesystem location.
/// </summary>
public sealed class PathResolution
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PathResolution"/> class.
    /// </summary>
    /// <param name="resolvedPath">The resolved absolute path.</param>
    /// <param name="exists">Whether a file exists at <paramref name="resolvedPath"/>.</param>
    public PathResolution(string resolvedPath, bool exists)
    {
        ResolvedPath = resolvedPath;
        Exists = exists;
    }

    /// <summary>
    /// Gets the resolved absolute path (relative hint expanded against the project root, or the
    /// absolute <see cref="FileEntry.FilePath"/> fallback).
    /// </summary>
    public string ResolvedPath { get; }

    /// <summary>
    /// Gets a value indicating whether a file exists at <see cref="ResolvedPath"/>.
    /// <c>false</c> means the clip is missing or was moved; the caller should surface this and
    /// offer a re-point.
    /// </summary>
    public bool Exists { get; }
}

/// <summary>
/// Resolves <see cref="FileEntry"/> paths for portability. Implements the resolution order
/// relative-hint (relative to the project root) -> absolute fallback, and computes the
/// forward-slash relative paths stored in <see cref="FileEntry.RelativePathHint"/>.
///
/// The resolver is stateless and safe to share.
/// </summary>
public sealed class PathResolver
{
    /// <summary>
    /// Resolves a file entry's stored path to an absolute filesystem path and reports whether the
    /// file exists at that location.
    /// </summary>
    /// <param name="entry">The file entry to resolve.</param>
    /// <param name="projectRoot">
    /// The project directory used as the base for relative hints. Required when a relative hint is
    /// present; when null/empty the absolute <see cref="FileEntry.FilePath"/> is used.
    /// </param>
    public PathResolution Resolve(FileEntry entry, string? projectRoot)
    {
        var absolute = ResolveToAbsolute(entry, projectRoot);
        var exists = File.Exists(absolute);
        return new PathResolution(absolute, exists);
    }

    /// <summary>
    /// Computes the absolute path for a file entry using the resolution order: relative hint
    /// (relative to <paramref name="projectRoot"/>) -> absolute fallback.
    /// </summary>
    public string ResolveToAbsolute(FileEntry entry, string? projectRoot)
    {
        if (TryResolveRelative(entry, projectRoot, out var relative))
            return relative;

        return entry.FilePath;
    }

    /// <summary>
    /// Computes a normalized forward-slash relative path from <paramref name="projectRoot"/> to an
    /// absolute path, for use as a <see cref="FileEntry.RelativePathHint"/>.
    /// </summary>
    public string ComputeRelativePath(string absolutePath, string projectRoot)
    {
        var relative = Path.GetRelativePath(projectRoot, absolutePath);
        return Normalize(relative);
    }

    /// <summary>
    /// Updates a file entry's relative hint relative to <paramref name="projectRoot"/> when the
    /// absolute path can be expressed within the root. Paths that escape the root (or a null root)
    /// leave the hint null so the absolute <see cref="FileEntry.FilePath"/> remains the fallback.
    /// </summary>
    public void UpdateRelativeHint(FileEntry entry, string? projectRoot)
    {
        if (string.IsNullOrWhiteSpace(projectRoot))
        {
            entry.RelativePathHint = null;
            return;
        }

        var absolute = Path.GetFullPath(entry.FilePath);
        var relative = ComputeRelativePath(absolute, projectRoot);

        if (relative.StartsWith("..", StringComparison.Ordinal))
        {
            // Media lives outside the project; keep the absolute fallback.
            entry.RelativePathHint = null;
            return;
        }

        entry.RelativePathHint = relative;
    }

    private static bool TryResolveRelative(FileEntry entry, string? projectRoot, out string resolved)
    {
        resolved = string.Empty;

        if (string.IsNullOrWhiteSpace(entry.RelativePathHint) || string.IsNullOrWhiteSpace(projectRoot))
            return false;

        var combined = Path.Combine(projectRoot!, entry.RelativePathHint!);
        resolved = Path.GetFullPath(combined);
        return true;
    }

    private static string Normalize(string relative) =>
        relative.Replace('\\', '/');
}

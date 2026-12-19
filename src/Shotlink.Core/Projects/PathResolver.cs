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
    public PathResolution(string resolvedPath, bool exists, bool isAccessBlocked = false,
        bool isAmbiguous = false)
    {
        ResolvedPath = resolvedPath;
        Exists = exists;
        IsAccessBlocked = isAccessBlocked;
        IsAmbiguous = isAmbiguous;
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

    /// <summary>Gets whether resolution was withheld because the user has not approved its root.</summary>
    public bool IsAccessBlocked { get; }

    /// <summary>Gets whether multiple approved candidates exist and require the user's choice.</summary>
    public bool IsAmbiguous { get; }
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
    private readonly MediaPathAccessPolicy _accessPolicy;
    private readonly IMediaFileSystem _fileSystem;

    /// <summary>Creates a resolver using the process-wide media approval policy.</summary>
    public PathResolver() : this(MediaPathAccessPolicy.Shared, new MediaFileSystem()) { }

    /// <summary>Creates a resolver using <paramref name="accessPolicy"/>.</summary>
    public PathResolver(MediaPathAccessPolicy accessPolicy) : this(accessPolicy, new MediaFileSystem()) { }

    internal PathResolver(MediaPathAccessPolicy accessPolicy, IMediaFileSystem fileSystem)
    {
        _accessPolicy = accessPolicy ?? throw new ArgumentNullException(nameof(accessPolicy));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    }

    /// <summary>The approval policy shared by this resolver's callers.</summary>
    public MediaPathAccessPolicy AccessPolicy => _accessPolicy;

    internal IMediaFileSystem FileSystem => _fileSystem;

    /// <summary>
    /// Checks whether a path is within an approved root and has no existing reparse-point
    /// component. This does not test whether the final file exists.
    /// </summary>
    public bool IsApprovedAndSafe(string path, string? projectScope = null)
    {
        try
        {
            return _accessPolicy.IsApproved(path, projectScope) && !HasReparsePointAncestor(path);
        }
        catch (Exception ex) when (IsInvalidPathException(ex) || ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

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
        if (string.IsNullOrWhiteSpace(entry.FilePath))
            return new PathResolution(entry.FilePath ?? string.Empty, false, isAccessBlocked: true);

        string? relative = null;
        try
        {
            if (TryResolveRelative(entry, projectRoot, out var candidate))
                relative = candidate;
        }
        catch (Exception ex) when (IsInvalidPathException(ex))
        {
            return new PathResolution(entry.FilePath, false, isAccessBlocked: true);
        }

        string original;
        try
        {
            original = Path.GetFullPath(entry.FilePath);
        }
        catch (Exception ex) when (IsInvalidPathException(ex))
        {
            return new PathResolution(entry.FilePath, false, isAccessBlocked: true);
        }

        var candidates = relative is null || PathEquals(relative, original)
            ? new[] { original }
            : new[] { relative, original };
        var existing = new List<string>();
        var hasBlockedCandidates = false;
        foreach (var candidatePath in candidates)
        {
            if (!IsApprovedAndSafe(candidatePath, projectRoot))
            {
                hasBlockedCandidates = true;
                continue;
            }

            if (_fileSystem.FileExists(candidatePath))
                existing.Add(candidatePath);
        }

        if (existing.Count > 1)
            return new PathResolution(relative ?? original, false, isAmbiguous: true);
        if (existing.Count == 1)
            return new PathResolution(existing[0], true);

        // Keep the preferred hinted location visible when both candidates are missing. It is the
        // most useful location to show for a project moved together with its media.
        return new PathResolution(relative ?? original, false,
            isAccessBlocked: hasBlockedCandidates);
    }

    /// <summary>
    /// Computes the absolute path for a file entry using the resolution order: relative hint
    /// (relative to <paramref name="projectRoot"/>) -> absolute fallback.
    /// </summary>
    public string ResolveToAbsolute(FileEntry entry, string? projectRoot)
    {
        return Resolve(entry, projectRoot).ResolvedPath;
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

    private static bool PathEquals(string left, string right) => string.Equals(left, right,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private bool HasReparsePointAncestor(string path)
    {
        var current = Path.GetFullPath(path);
        var components = new Stack<string>();
        while (!string.IsNullOrWhiteSpace(current))
        {
            components.Push(current);
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || PathEquals(parent, current))
                break;
            current = parent;
        }

        // Inspect parents first so an existing link is never followed to inspect a child.
        while (components.TryPop(out var component))
        {
            try
            {
                if ((_fileSystem.GetAttributes(component) & FileAttributes.ReparsePoint) != 0)
                    return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // A missing component cannot be a reparse point.
                break;
            }
        }

        return false;
    }

    private static string Normalize(string relative) =>
        relative.Replace('\\', '/');

    private static bool IsInvalidPathException(Exception exception) => exception is ArgumentException
        or NotSupportedException or PathTooLongException;
}

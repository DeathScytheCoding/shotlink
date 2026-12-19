namespace Shotlink.Core.Projects;

/// <summary>
/// Tracks media roots the user explicitly approved during the current application session.
/// Project paths and paths stored inside a received project are never approvals by themselves.
/// </summary>
public sealed class MediaPathAccessPolicy
{
    private static readonly Lazy<MediaPathAccessPolicy> ProcessPolicy = new(() => new MediaPathAccessPolicy());
    private readonly object _gate = new();
    private readonly List<(string Scope, string Root, bool IsFile)> _approvedPaths = new();

    /// <summary>Gets the process-wide policy used by the desktop application's shared services.</summary>
    public static MediaPathAccessPolicy Shared => ProcessPolicy.Value;

    /// <summary>Approves a folder selected by the user for media access.</summary>
    public void ApproveRoot(string root, string? projectScope = null)
        => AddApproval(root, projectScope, isFile: false);

    /// <summary>Approves one media file explicitly selected by the user.</summary>
    public void ApproveFile(string filePath, string? projectScope = null)
        => AddApproval(filePath, projectScope, isFile: true);

    internal void RevokeFile(string filePath, string? projectScope)
    {
        var path = TrimEndingSeparator(Path.GetFullPath(filePath));
        var scope = NormalizeScope(projectScope);
        lock (_gate)
            _approvedPaths.RemoveAll(item => item.IsFile && PathComparer.Equals(item.Scope, scope)
                && PathComparer.Equals(item.Root, path));
    }

    private void AddApproval(string path, string? projectScope, bool isFile)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("An approved media path is required.", nameof(path));

        var fullPath = Path.GetFullPath(path);
        var scope = NormalizeScope(projectScope);
        lock (_gate)
        {
            var normalizedRoot = TrimEndingSeparator(fullPath);
            if (!_approvedPaths.Any(item => item.IsFile == isFile
                                            && PathComparer.Equals(item.Scope, scope)
                                            && PathComparer.Equals(item.Root, normalizedRoot)))
                _approvedPaths.Add((scope, normalizedRoot, isFile));
        }
    }

    /// <summary>Revokes all media-root approvals, normally when the active project changes.</summary>
    public void Clear(string? projectScope = null)
    {
        var scope = NormalizeScope(projectScope);
        lock (_gate)
            _approvedPaths.RemoveAll(item => PathComparer.Equals(item.Scope, scope));
    }

    /// <summary>Returns true when <paramref name="path"/> is within a root approved by the user.</summary>
    public bool IsApproved(string path, string? projectScope = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var fullPath = Path.GetFullPath(path);
        var scope = NormalizeScope(projectScope);
        lock (_gate)
        {
            foreach (var approval in _approvedPaths)
            {
                if (!PathComparer.Equals(approval.Scope, scope))
                    continue;
                var root = approval.Root;
                if (PathComparer.Equals(root, fullPath))
                    return true;
                if (approval.IsFile)
                    continue;

                var relative = Path.GetRelativePath(root, fullPath);
                if (!Path.IsPathRooted(relative)
                    && relative != ".."
                    && !relative.StartsWith(".." + Path.DirectorySeparatorChar, PathComparison)
                    && !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, PathComparison))
                    return true;
            }
        }

        return false;
    }

    private static string TrimEndingSeparator(string path)
    {
        var root = Path.GetPathRoot(path);
        return string.Equals(path, root, PathComparison)
            ? path
            : path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static string NormalizeScope(string? scope) => string.IsNullOrWhiteSpace(scope)
        ? string.Empty
        : TrimEndingSeparator(Path.GetFullPath(scope));

    internal static bool SameScope(string? first, string? second) =>
        PathComparer.Equals(NormalizeScope(first), NormalizeScope(second));

    private static StringComparer PathComparer => OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
}

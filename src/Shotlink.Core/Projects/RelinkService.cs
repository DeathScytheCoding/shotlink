using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects;

/// <summary>How a missing media file matched files found in the chosen relink folder.</summary>
public enum RelinkMatchKind
{
    /// <summary>No file with the same name was found.</summary>
    Unmatched,

    /// <summary>Exactly one file with the same name was found.</summary>
    Matched,

    /// <summary>Multiple replacements were found, or missing entries compete for a replacement.</summary>
    Ambiguous
}

/// <summary>
/// One missing media file and the candidate replacement paths found for it (V1-11).
/// </summary>
/// <param name="FileId">The FileEntry id (preserved by relinking, so shot links survive).</param>
/// <param name="FileName">The file name being searched for.</param>
/// <param name="OldPath">The currently stored (missing) path.</param>
/// <param name="Candidates">Absolute paths of files with the same name under the search folder.</param>
public sealed record RelinkProposal(Guid FileId, string FileName, string OldPath, IReadOnlyList<string> Candidates)
{
    /// <summary>Whether another missing entry is eligible for the same candidates.</summary>
    public bool SharesCandidates { get; init; }

    /// <summary>Match classification derived from the available candidates and competing entries.</summary>
    public RelinkMatchKind Kind => Candidates.Count switch
    {
        0 => RelinkMatchKind.Unmatched,
        1 when !SharesCandidates => RelinkMatchKind.Matched,
        _ => RelinkMatchKind.Ambiguous
    };
}

/// <summary>
/// Finds replacement files for missing media (V1-10/V1-11) and applies a chosen relink in place
/// (V1-12): the <see cref="FileEntry"/> keeps its Id, so shot links are never recreated. Matching is
/// by file name only; the preview never changes anything and ambiguous matches are never auto-bound.
/// </summary>
public sealed class RelinkService
{
    private readonly PathResolver _resolver;

    /// <summary>Initializes a new instance of the <see cref="RelinkService"/> class.</summary>
    public RelinkService(PathResolver? resolver = null) => _resolver = resolver ?? new PathResolver();

    /// <summary>
    /// Builds a preview: for every media file that is currently missing, lists the same-named files
    /// found (recursively) under <paramref name="searchFolder"/>. Nothing is modified.
    /// </summary>
    public async Task<IReadOnlyList<RelinkProposal>> PreviewAsync(
        DbContextOptions<ProductionContext> options,
        string? projectRoot,
        string searchFolder,
        CancellationToken cancellationToken = default)
    {
        searchFolder = Path.GetFullPath(searchFolder);
        var searchResolver = new PathResolver(new MediaPathAccessPolicy(), _resolver.FileSystem);
        searchResolver.AccessPolicy.ApproveRoot(searchFolder, projectRoot);
        if (!searchResolver.IsApprovedAndSafe(searchFolder, projectRoot))
            throw new UnauthorizedAccessException("Relink folders cannot be reparse points or contain reparse-point ancestors.");
        if (!_resolver.FileSystem.DirectoryExists(searchFolder))
            throw new DirectoryNotFoundException($"Folder not found: {searchFolder}");

        await using var context = new ProductionContext(options);
        var entries = await context.FileEntries.AsNoTracking().OrderBy(e => e.FileName).ToListAsync(cancellationToken);
        var missing = entries.Where(e => !_resolver.Resolve(e, projectRoot).Exists).ToList();
        if (missing.Count == 0)
            return Array.Empty<RelinkProposal>();

        var nameCounts = missing.CountBy(m => m.FileName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        var missingIds = missing.Select(m => m.Id).ToHashSet();
        var occupiedPaths = entries.Where(e => !missingIds.Contains(e.Id))
            .SelectMany(e => new[] { e.FilePath, _resolver.ResolveToAbsolute(e, projectRoot) })
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = await Task.Run(() =>
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var enumeration = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            };
            foreach (var path in _resolver.FileSystem.EnumerateFiles(searchFolder, "*", enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                if (!nameCounts.ContainsKey(name) || !searchResolver.IsApprovedAndSafe(path, projectRoot))
                    continue;
                var fullPath = Path.GetFullPath(path);
                if (occupiedPaths.Contains(fullPath))
                    continue;
                if (!map.TryGetValue(name, out var list))
                    map[name] = list = new List<string>();
                list.Add(fullPath);
            }

            return map;
        }, cancellationToken);

        return missing
            .Select(m => new RelinkProposal(
                m.Id,
                m.FileName,
                _resolver.ResolveToAbsolute(m, projectRoot),
                found.TryGetValue(m.FileName, out var candidates) ? candidates.Order(StringComparer.OrdinalIgnoreCase).ToList() : Array.Empty<string>())
            {
                SharesCandidates = nameCounts[m.FileName] > 1,
            })
            .ToList();
    }

    /// <summary>
    /// Applies the chosen replacements: updates path, relative hint, size and modified time on the
    /// existing entry (identity and shot links untouched). Choices pointing at a missing file, or at
    /// a path already used by another media entry, are skipped. If multiple entries request the
    /// same target, all of those choices are skipped. Returns the ids actually relinked.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> ApplyAsync(
        DbContextOptions<ProductionContext> options,
        string? projectRoot,
        IReadOnlyDictionary<Guid, string> choices,
        CancellationToken cancellationToken = default)
    {
        var applied = new List<Guid>();
        if (choices.Count == 0)
            return applied;

        var targets = choices.ToDictionary(choice => choice.Key, choice => Path.GetFullPath(choice.Value));
        var targetResolver = new PathResolver(new MediaPathAccessPolicy(), _resolver.FileSystem);
        foreach (var target in targets.Values)
            targetResolver.AccessPolicy.ApproveFile(target, projectRoot);
        var targetCounts = targets.Values.CountBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(StringComparer.OrdinalIgnoreCase);
        await using var context = new ProductionContext(options);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var entries = await context.FileEntries.ToListAsync(cancellationToken);
        var selectedEntries = entries.Where(e => targets.ContainsKey(e.Id) && !_resolver.Resolve(e, projectRoot).Exists).ToList();
        var pathOwners = entries.SelectMany(e => new[] { e.FilePath, _resolver.ResolveToAbsolute(e, projectRoot) }
                .Select(path => (e.Id, Path: Path.GetFullPath(path))))
            .ToLookup(entry => entry.Path, entry => entry.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var entry in selectedEntries)
        {
            var target = targets[entry.Id];
            if (!targetResolver.IsApprovedAndSafe(target, projectRoot))
                continue;

            if (targetCounts[target] > 1 || pathOwners[target].Any(id => id != entry.Id) || !_resolver.FileSystem.FileExists(target))
                continue;

            var info = _resolver.FileSystem.GetMetadata(target);
            if (!entry.MatchesFileFingerprint(info.Length, info.LastWriteTimeUtc))
                entry.ClearProbeMetadata();

            entry.FilePath = target;
            entry.FileSize = info.Length;
            entry.LastModifiedUtc = info.LastWriteTimeUtc;
            _resolver.UpdateRelativeHint(entry, projectRoot);
            applied.Add(entry.Id);
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        foreach (var id in applied)
            _resolver.AccessPolicy.ApproveFile(targets[id], projectRoot);
        return applied;
    }
}

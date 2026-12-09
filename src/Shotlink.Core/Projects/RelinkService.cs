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

    /// <summary>More than one file with the same name was found; the user must choose.</summary>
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
    /// <summary>Match classification derived from the candidate count.</summary>
    public RelinkMatchKind Kind => Candidates.Count switch
    {
        0 => RelinkMatchKind.Unmatched,
        1 => RelinkMatchKind.Matched,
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
        if (!Directory.Exists(searchFolder))
            throw new DirectoryNotFoundException($"Folder not found: {searchFolder}");

        await using var context = new ProductionContext(options);
        var entries = await context.FileEntries.AsNoTracking().OrderBy(e => e.FileName).ToListAsync(cancellationToken);
        var missing = entries.Where(e => e.IsMissing(projectRoot)).ToList();
        if (missing.Count == 0)
            return Array.Empty<RelinkProposal>();

        var wanted = missing.Select(m => m.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = await Task.Run(() =>
        {
            var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var enumeration = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var path in Directory.EnumerateFiles(searchFolder, "*", enumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = Path.GetFileName(path);
                if (!wanted.Contains(name))
                    continue;
                if (!map.TryGetValue(name, out var list))
                    map[name] = list = new List<string>();
                list.Add(Path.GetFullPath(path));
            }

            return map;
        }, cancellationToken);

        return missing
            .Select(m => new RelinkProposal(
                m.Id,
                m.FileName,
                _resolver.ResolveToAbsolute(m, projectRoot),
                found.TryGetValue(m.FileName, out var c) ? c.Order(StringComparer.OrdinalIgnoreCase).ToList() : new List<string>()))
            .ToList();
    }

    /// <summary>
    /// Applies the chosen replacements: updates path, relative hint, size and modified time on the
    /// existing entry (identity and shot links untouched). Choices pointing at a missing file, or at
    /// a path already used by another media entry, are skipped. Returns the ids actually relinked.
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

        await using var context = new ProductionContext(options);
        var ids = choices.Keys.ToList();
        var entries = await context.FileEntries.Where(e => ids.Contains(e.Id)).ToListAsync(cancellationToken);
        var otherPaths = (await context.FileEntries.Where(e => !ids.Contains(e.Id)).Select(e => e.FilePath).ToListAsync(cancellationToken))
            .Select(p => Path.GetFullPath(p))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedNow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var target = Path.GetFullPath(choices[entry.Id]);
            var info = new FileInfo(target);
            if (!info.Exists || otherPaths.Contains(target) || !usedNow.Add(target))
                continue;

            entry.FilePath = target;
            entry.FileSize = info.Length;
            entry.LastModifiedUtc = info.LastWriteTimeUtc;
            _resolver.UpdateRelativeHint(entry, projectRoot);
            applied.Add(entry.Id);
        }

        await context.SaveChangesAsync(cancellationToken);
        return applied;
    }
}

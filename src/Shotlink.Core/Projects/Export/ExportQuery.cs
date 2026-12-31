using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Projects.Export;

/// <summary>
/// Loads the shots of a project into the format-neutral <see cref="ExportableShot"/> model that
/// every <see cref="IProjectFormatExporter"/> renders. Mirrors
/// <see cref="Projects.ClipFolderExporter.ExportAsync"/> exactly: a short-lived
/// <see cref="ProductionContext"/>, <see cref="EntityFrameworkCore.DbQuery{TEntity}.AsNoTracking()"/>
/// reads, each shot's <see cref="ShotClips"/> ordered by <see cref="ShotClip.Order"/> with their
/// <see cref="FileEntry"/> included, and each media path resolved through <see cref="Projects.PathResolver"/>.
///
/// Shots are emitted in the user's stored shot order; a shot with zero clips is still emitted with an empty
/// <see cref="ExportableShot.Clips"/> so empty shots stay reportable. Every clip is recorded, and
/// its missing state is flagged (never skipped) so exporters can surface it.
/// </summary>
public static class ExportQuery
{
    /// <summary>
    /// Loads every shot in the active project as an <see cref="ExportableShot"/> with its clips
    /// grouped and ordered. All DB work is done on a short-lived <see cref="ProductionContext"/>.
    /// </summary>
    /// <param name="options">The active store's context options.</param>
    /// <param name="projectRoot">
    /// The active project's directory used as the base for resolving relative media hints. Null/empty
    /// for an unsaved session; <see cref="Projects.PathResolver"/> then falls back to the stored
    /// absolute <see cref="Entities.FileEntry.FilePath"/>.
    /// </param>
    /// <param name="cancellationToken">Token used to cancel the load.</param>
    /// <param name="pathResolver">
    /// Stateless path resolver. Optional so callers/tests can inject a shared instance; a new one is
    /// created when null.
    /// </param>
    /// <returns>The shots, in stored shot order, each with its ordered clips.</returns>
    public static async Task<List<ExportableShot>> LoadShotsAsync(
        DbContextOptions<ProductionContext> options,
        string? projectRoot,
        CancellationToken cancellationToken = default,
        Projects.PathResolver? pathResolver = null)
    {
        pathResolver ??= new Projects.PathResolver();

        await using var context = new ProductionContext(options);

        // Emit shots in the user's stored order (CreatedAt breaks ties) so bins and their per-shot
        // Order are stable across runs.
        var shots = await context.Shots
            .AsNoTracking()
            .Include(shot => shot.Clips).ThenInclude(link => link.FileEntry)
            .AsSplitQuery()
            .OrderBy(s => s.Order)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var result = new List<ExportableShot>(shots.Count);
        var order = 0;
        var resolvedPaths = new Dictionary<Guid, Projects.PathResolution>();

        foreach (var shot in shots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var clips = shot.Clips.OrderBy(link => link.Order).ThenBy(link => link.ClipId);

            var exportableClips = new List<ExportableClip>();
            foreach (var link in clips)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = link.FileEntry;
                if (entry is null)
                    continue; // No media row to export; skip rather than fabricate a clip.

                if (!resolvedPaths.TryGetValue(entry.Id, out var resolution))
                {
                    resolution = pathResolver.Resolve(entry, projectRoot);
                    resolvedPaths.Add(entry.Id, resolution);
                }
                exportableClips.Add(new ExportableClip
                {
                    ClipId = entry.Id,
                    FileName = entry.FileName,
                    ResolvedPath = resolution.ResolvedPath,
                    IsMissing = !resolution.Exists && !resolution.IsAccessBlocked && !resolution.IsAmbiguous,
                    IsAccessBlocked = resolution.IsAccessBlocked,
                    IsAmbiguous = resolution.IsAmbiguous,
                    Duration = entry.Duration,
                    Width = entry.Width,
                    Height = entry.Height,
                    Codec = entry.Codec,
                    FileSize = entry.FileSize,
                });
            }

            result.Add(new ExportableShot
            {
                ShotId = shot.Id,
                Name = shot.Name,
                Notes = shot.Notes,
                Order = order,
                Clips = exportableClips,
            });

            order++;
        }

        return result;
    }
}

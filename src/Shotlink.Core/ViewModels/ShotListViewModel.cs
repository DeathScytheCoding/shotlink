using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model for the shot list panel.
/// Loads Shots from the database, manages clip linking/unlinking, and owns all
/// database access for shots. Status is always derived via <see cref="ShotStatusCalculator"/>.
/// </summary>
public partial class ShotListViewModel : BaseViewModel
{
    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly ILogger<ShotListViewModel> _logger;
    private readonly IProjectService? _projectService;

    /// <summary>
    /// Generation counter for the in-progress load. Incremented at the start of a load and
    /// only reset to zero by whichever concurrent load wins the <see cref="Interlocked.Exchange"/>
    /// in its finally block, so the reset always belongs to the last load that finished.
    /// </summary>
    private int _loadGeneration;

    /// <summary>
    /// Gets the observable collection of shots for UI binding.
    /// </summary>
    public ObservableCollection<ShotItemViewModel> Shots { get; } = new();

    /// <summary>
    /// Gets or sets the currently selected shot.
    /// Bound two-way to the shot list selection; used as the target when linking a clip.
    /// </summary>
    [ObservableProperty]
    private ShotItemViewModel? _selectedShot;

    /// <summary>
    /// Gets or sets a value indicating whether the view model is busy loading.
    /// </summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>
    /// Gets or sets a value indicating whether the shots collection has items.
    /// Used to show/hide the empty-state placeholder.
    /// </summary>
    [ObservableProperty]
    private bool _hasShots;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShotListViewModel"/> class.
    /// </summary>
    public ShotListViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        ILogger<ShotListViewModel> logger,
        IProjectService? projectService = null)
    {
        _dbOptions = dbOptions;
        _logger = logger;
        _projectService = projectService;
    }

    /// <summary>
    /// Loads all shots from the database and populates the observable collection.
    /// Resolves linked clip file names in a single query and self-heals any status drift
    /// using the calculator before building view models.
    /// A second invocation while a load is already running does not launch a concurrent load;
    /// the load generation counter guards against overlapping loads racing on the collection.
    /// </summary>
    [RelayCommand]
    public async Task LoadShotsAsync()
    {
        // Re-entry guard: if a load is already in progress, don't start a concurrent one.
        // Claim the generation here so the reset in `finally` is attributed to the load that
        // actually ran, preventing a stale load from clearing a fresh load's repopulated state.
        if (Interlocked.Increment(ref _loadGeneration) != 1)
        {
            Interlocked.Decrement(ref _loadGeneration);
            return;
        }

        IsLoading = true;

        try
        {
            await using var context = new ProductionContext(_dbOptions);

            var shots = await context.Shots
                .Include(s => s.Clips)
                .OrderBy(s => s.CreatedAt)
                .ToListAsync();

            // Resolve file names for every linked clip in one query.
            var clipIds = shots.SelectMany(s => s.Clips).Select(sc => sc.ClipId).Distinct().ToList();
            var nameLookup = await context.FileEntries
                .Where(fe => clipIds.Contains(fe.Id))
                .ToDictionaryAsync(fe => fe.Id, fe => fe.FileName);

            // Self-heal: recompute every shot's status via the calculator and persist any drift.
            bool anyDrift = false;
            foreach (var shot in shots)
            {
                var computed = ShotStatusCalculator.Calculate(shot.Clips.Count, shot.MinimumClipsWanted);
                if (computed != shot.Status)
                {
                    shot.Status = computed;
                    anyDrift = true;
                }
            }

            if (anyDrift)
                await context.SaveChangesAsync();

            // Rebuild the collection on the caller's context (UI thread when called from UI).
            Shots.Clear();
            foreach (var shot in shots)
            {
                var linkedClips = shot.Clips
                    .Select(sc => new LinkedClip(sc.ClipId, nameLookup.GetValueOrDefault(sc.ClipId, string.Empty)))
                    .ToList();

                Shots.Add(new ShotItemViewModel(shot, linkedClips, this));
            }

            HasShots = shots.Count > 0;
            RaiseStatus(shots.Count > 0
                ? $"Loaded {shots.Count} shot(s)."
                : "No shots yet.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load shots from the database.");
            RaiseStatus($"Error loading shots: {ex.Message}");
        }
        finally
        {
            // Atomically claim the reset. A concurrent LoadShotsAsync uses the same
            // Interlocked.Exchange, so whichever caller wins owns the reset — this prevents
            // an earlier canceled load from clearing the collection a fresh load just repopulated.
            var claimed = Interlocked.Exchange(ref _loadGeneration, 0);
            if (claimed == 1)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>
    /// Links a FileEntry (clip) to a Shot by creating a ShotClip record.
    /// Prevents duplicate links for the same Shot/Clip pair. After linking, the shot's
    /// status is recomputed via the calculator and persisted.
    /// </summary>
    /// <param name="shotId">The target shot's ID.</param>
    /// <param name="clipId">The FileEntry's ID to link.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> LinkClipToShotAsync(Guid shotId, Guid clipId)
    {
        await using var context = new ProductionContext(_dbOptions);

        try
        {
            // Verify the Shot exists.
            var shot = await context.Shots.FirstOrDefaultAsync(s => s.Id == shotId);
            if (shot is null)
                return (false, "Shot not found.");

            // Verify the FileEntry exists.
            var fileEntry = await context.FileEntries.FirstOrDefaultAsync(fe => fe.Id == clipId);
            if (fileEntry is null)
                return (false, "File entry not found.");

            // Check for duplicate link.
            var alreadyLinked = await context.ShotClips
                .AnyAsync(sc => sc.ShotId == shotId && sc.ClipId == clipId);

            if (alreadyLinked)
                return (false, "This clip is already linked to the shot.");

            // Determine the next Order value from existing clips for this shot.
            var maxOrder = await context.ShotClips
                .Where(sc => sc.ShotId == shotId)
                .Select(sc => (int?)sc.Order)
                .MaxAsync() ?? -1;

            context.ShotClips.Add(new ShotClip
            {
                ShotId = shotId,
                ClipId = clipId,
                Order = maxOrder + 1
            });

            // Recompute status via the single source of truth and persist.
            // Count existing rows BEFORE saving; the new row is not yet in the DB.
            var existingCount = await context.ShotClips.CountAsync(sc => sc.ShotId == shotId);
            var newCount = existingCount + 1;
            shot.Status = ShotStatusCalculator.Calculate(newCount, shot.MinimumClipsWanted);
            await context.SaveChangesAsync();

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            // Update the in-memory view model to reflect the new clip count and status.
            var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
            if (shotVm is not null)
            {
                shotVm.ClipCount = newCount;
                shotVm.Status = shot.Status;
                shotVm.LinkedClips.Add(new LinkedClip(clipId, fileEntry.FileName));
            }

            return (true, $"Linked '{fileEntry.FileName}' to '{shot.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to link clip {ClipId} to shot {ShotId}.", clipId, shotId);
            return (false, $"Error linking clip: {ex.Message}");
        }
    }

    /// <summary>
    /// Unlinks a FileEntry (clip) from a Shot by deleting only the ShotClip row.
    /// The FileEntry is preserved (Restrict relationship). After unlinking, the shot's
    /// status is recomputed via the calculator and persisted.
    /// </summary>
    /// <param name="shotId">The source shot's ID.</param>
    /// <param name="clipId">The FileEntry's ID to unlink.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> UnlinkClipFromShotAsync(Guid shotId, Guid clipId)
    {
        await using var context = new ProductionContext(_dbOptions);

        try
        {
            var shot = await context.Shots.Include(s => s.Clips).FirstOrDefaultAsync(s => s.Id == shotId);
            if (shot is null)
                return (false, "Shot not found.");

            var link = await context.ShotClips.FirstOrDefaultAsync(sc => sc.ShotId == shotId && sc.ClipId == clipId);
            if (link is null)
                return (false, "Clip is not linked to this shot.");

            // Delete only the ShotClip row; the FileEntry is preserved.
            context.ShotClips.Remove(link);

            // Count existing rows BEFORE saving; subtract 1 for the one being removed.
            var existingCount = await context.ShotClips.CountAsync(sc => sc.ShotId == shotId);
            var newCount = existingCount - 1;
            shot.Status = ShotStatusCalculator.Calculate(newCount, shot.MinimumClipsWanted);
            await context.SaveChangesAsync();

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
            if (shotVm is not null)
            {
                var linked = shotVm.LinkedClips.FirstOrDefault(c => c.ClipId == clipId);
                if (linked is not null)
                    shotVm.LinkedClips.Remove(linked);

                shotVm.ClipCount = newCount;
                shotVm.Status = shot.Status;
            }

            return (true, "Clip unlinked.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to unlink clip {ClipId} from shot {ShotId}.", clipId, shotId);
            return (false, $"Error unlinking clip: {ex.Message}");
        }
    }

    /// <summary>
    /// Creates a new shot and adds it to the database. New shots always start as Missing
    /// (0 clips) but store the optional minimum.
    /// </summary>
    /// <param name="name">The shot name.</param>
    /// <param name="notes">Optional notes for the shot.</param>
    /// <param name="minimumClipsWanted">Optional minimum clip count (null = no minimum). Must be >= 0 when set.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> CreateShotAsync(string name, string? notes, int? minimumClipsWanted)
    {
        await using var context = new ProductionContext(_dbOptions);

        try
        {
            if (minimumClipsWanted is not null && minimumClipsWanted < 0)
                return (false, "Minimum clips wanted must be zero or greater.");

            var shot = new Shot
            {
                Name = name,
                Notes = notes,
                Status = ShotStatus.Missing,
                MinimumClipsWanted = minimumClipsWanted
            };

            context.Shots.Add(shot);
            await context.SaveChangesAsync();

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            Shots.Add(new ShotItemViewModel(shot, Enumerable.Empty<LinkedClip>(), this));
            HasShots = true;
            RaiseStatus($"Created shot '{name}'.");

            return (true, "Shot created successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create shot '{Name}'.", name);
            return (false, $"Error creating shot: {ex.Message}");
        }
    }

    /// <summary>
    /// Updates a shot's name, notes, and minimum clips wanted. After updating, the status
    /// is recomputed via the calculator and persisted.
    /// </summary>
    /// <param name="shotId">The shot's ID.</param>
    /// <param name="name">The new shot name.</param>
    /// <param name="notes">Optional notes for the shot.</param>
    /// <param name="minimumClipsWanted">Optional minimum clip count (null = no minimum). Must be >= 0 when set.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> UpdateShotAsync(Guid shotId, string name, string? notes, int? minimumClipsWanted)
    {
        await using var context = new ProductionContext(_dbOptions);

        try
        {
            if (minimumClipsWanted is not null && minimumClipsWanted < 0)
                return (false, "Minimum clips wanted must be zero or greater.");

            var shot = await context.Shots.FirstOrDefaultAsync(s => s.Id == shotId);
            if (shot is null)
                return (false, "Shot not found.");

            shot.Name = name;
            shot.Notes = notes;
            shot.MinimumClipsWanted = minimumClipsWanted;

            var count = await context.ShotClips.CountAsync(sc => sc.ShotId == shotId);
            shot.Status = ShotStatusCalculator.Calculate(count, shot.MinimumClipsWanted);
            await context.SaveChangesAsync();

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
            if (shotVm is not null)
            {
                shotVm.Name = name;
                shotVm.Notes = notes;
                shotVm.MinimumClipsWanted = minimumClipsWanted;
                shotVm.ClipCount = count;
                shotVm.Status = shot.Status;
            }

            return (true, "Shot updated.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update shot '{ShotId}'.", shotId);
            return (false, $"Error updating shot: {ex.Message}");
        }
    }
}

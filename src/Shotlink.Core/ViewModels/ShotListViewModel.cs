using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model for the shot list panel.
/// Loads Shots from the database and manages clip linking.
/// </summary>
public partial class ShotListViewModel : BaseViewModel
{
    private readonly DbContextOptions<ProductionContext> _dbOptions;
    private readonly ILogger<ShotListViewModel> _logger;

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
    /// Gets or sets a status message for the shot list panel.
    /// </summary>
    [ObservableProperty]
    private string? _statusMessage;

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
    public ShotListViewModel(DbContextOptions<ProductionContext> dbOptions, ILogger<ShotListViewModel> logger)
    {
        _dbOptions = dbOptions;
        _logger = logger;
    }

    /// <summary>
    /// Loads all shots from the database and populates the observable collection.
    /// </summary>
    [RelayCommand]
    public async Task LoadShotsAsync()
    {
        IsLoading = true;
        StatusMessage = null;

        try
        {
            await using var context = new ProductionContext(_dbOptions);
            var shots = await context.Shots
                .Include(s => s.Clips)
                .OrderBy(s => s.CreatedAt)
                .ToListAsync();

            // Self-heal rows created before the Linked status existed: a shot with at least one
            // clip can no longer be "Missing". Flip it in place (same Guid, same row) and persist once.
            var stale = shots.Where(s => s.Status == ShotStatus.Missing && s.Clips.Count > 0).ToList();
            if (stale.Count > 0)
            {
                foreach (var shot in stale)
                    shot.Status = ShotStatus.Linked;

                await context.SaveChangesAsync();
            }

            // Rebuild the collection on the caller's context (UI thread when called from UI).
            Shots.Clear();
            foreach (var shot in shots)
            {
                Shots.Add(new ShotItemViewModel(shot));
            }

            HasShots = shots.Count > 0;
            StatusMessage = shots.Count > 0
                ? $"Loaded {shots.Count} shot(s)."
                : "No shots yet.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load shots from the database.");
            StatusMessage = $"Error loading shots: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Links a FileEntry (clip) to a Shot by creating a ShotClip record.
    /// Prevents duplicate links for the same Shot/Clip pair.
    /// </summary>
    /// <param name="shotId">The target shot's ID.</param>
    /// <param name="clipId">The FileEntry's ID to link.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> LinkClipToShotAsync(Guid shotId, Guid clipId)
    {
        await using var context = new ProductionContext(_dbOptions);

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

        var newClip = new ShotClip
        {
            ShotId = shotId,
            ClipId = clipId,
            Order = maxOrder + 1
        };

        // The first linked clip removes the "Missing" status from the database; later clips keep it.
        if (shot.Status == ShotStatus.Missing)
        {
            // Re-fetch and update to persist the status change back to the database.
            var updatedShot = await context.Shots.SingleAsync(s => s.Id == shotId);
            updatedShot.Status = ShotStatus.Linked;
        }

        context.ShotClips.Add(newClip);
        await context.SaveChangesAsync();

        // Update the in-memory view model to reflect the new clip count and status change.
        var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
        if (shotVm is not null)
        {
            shotVm.ClipCount++;
            shotVm.LastLinkMessage = $"Linked: {fileEntry.FileName}";
            if (shotVm.Status != ShotStatus.Linked)
                shotVm.Status = ShotStatus.Linked;
        }

        return (true, $"Linked '{fileEntry.FileName}' to '{shot.Name}'.");
    }

    /// <summary>
    /// Refreshes the clip count for a specific shot after an external change.
    /// </summary>
    public async Task RefreshShotAsync(Guid shotId)
    {
        await using var context = new ProductionContext(_dbOptions);
        var count = await context.ShotClips.CountAsync(sc => sc.ShotId == shotId);

        var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
        if (shotVm is not null)
            shotVm.ClipCount = count;
    }

    /// <summary>
    /// Creates a new shot and adds it to the database.
    /// </summary>
    /// <param name="name">The shot name.</param>
    /// <param name="notes">Optional notes for the shot.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> CreateShotAsync(string name, string? notes)
    {
        await using var context = new ProductionContext(_dbOptions);

        try
        {
            var shot = new Shot
            {
                Name = name,
                Notes = notes,
                Status = ShotStatus.Missing
            };

            context.Shots.Add(shot);
            await context.SaveChangesAsync();

            // Update the in-memory view model to reflect the new shot.
            var shotVm = new ShotItemViewModel(shot);
            Shots.Add(shotVm);
            HasShots = true;
            StatusMessage = $"Created shot '{name}'.";

            return (true, "Shot created successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create shot '{Name}'.", name);
            return (false, $"Error creating shot: {ex.Message}");
        }
    }
}

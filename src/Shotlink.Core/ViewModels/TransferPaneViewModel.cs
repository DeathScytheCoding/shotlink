using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Logging;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Read-only right-pane view model for the Transfer page. Lists the clips linked to the currently
/// selected shot with richer per-clip metadata (duration, resolution, codec, file size) resolved
/// from the <see cref="FileEntry"/> rows. Mirrors <see cref="ShotListViewModel"/>'s no-throw
/// pattern: a database hiccup logs and clears the pane rather than surfacing an exception to the UI.
/// </summary>
public partial class TransferPaneViewModel : BaseViewModel
{
    private DbContextOptions<ProductionContext> _dbOptions = null!;
    private readonly ILogger<TransferPaneViewModel> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TransferPaneViewModel"/> class.
    /// </summary>
    /// <param name="dbOptions">The active store's context options. Re-pointed on project change.</param>
    /// <param name="logger">Diagnostic logger for load failures.</param>
    public TransferPaneViewModel(DbContextOptions<ProductionContext> dbOptions, ILogger<TransferPaneViewModel> logger)
    {
        _dbOptions = dbOptions;
        _logger = logger;
    }

    /// <summary>
    /// Gets or sets the current active store's context options. Re-pointed by
    /// <see cref="MainWindowViewModel"/> when the active project changes, mirroring
    /// <see cref="ShotListViewModel.DbOptions"/>.
    /// </summary>
    public DbContextOptions<ProductionContext> DbOptions
    {
        get => _dbOptions;
        set => _dbOptions = value;
    }

    /// <summary>The clips currently loaded for the selected shot, ordered by their link order.</summary>
    public ObservableCollection<TransferClipViewModel> Clips { get; } = new();

    /// <summary>Whether a clip load is currently in progress.</summary>
    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Whether a shot is currently selected (so a shot-specific hint may be shown).</summary>
    [ObservableProperty]
    private bool _hasShot;

    /// <summary>Whether clips were loaded for the selected shot.</summary>
    [ObservableProperty]
    private bool _hasClips;

    /// <summary>
    /// True when a shot is selected but has no linked clips — used to show the "No clips linked"
    /// hint. Derived so it updates automatically as <see cref="HasShot"/> and <see cref="HasClips"/>
    /// change.
    /// </summary>
    public bool ShowNoClipsHint => HasShot && !HasClips;

    /// <summary>
    /// Loads the clips linked to <paramref name="shot"/>, ordered by their link <c>Order</c>. When
    /// <paramref name="shot"/> is <c>null</c> the pane is cleared into the "select a shot" empty
    /// state. Failures are logged and cleared rather than thrown.
    /// </summary>
    /// <param name="shot">The selected shot, or <c>null</c> to clear the pane.</param>
    public async Task LoadForSelectedShotAsync(ShotItemViewModel? shot)
    {
        try
        {
            if (shot is null)
            {
                Clips.Clear();
                HasShot = HasClips = false;
                return;
            }

            HasShot = true;
            IsLoading = true;

            await using var context = new ProductionContext(_dbOptions);
            var links = await context.ShotClips
                .Where(sc => sc.ShotId == shot.ShotId)
                .OrderBy(sc => sc.Order)
                .Include(sc => sc.FileEntry)
                .ToListAsync();

            Clips.Clear();
            foreach (var link in links)
            {
                if (link.FileEntry is { } fe)
                {
                    Clips.Add(new TransferClipViewModel(fe));
                }
            }

            HasClips = Clips.Count > 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load clips for shot {ShotId}.", shot?.ShotId);
            Clips.Clear();
            HasShot = HasClips = false;
        }
        finally
        {
            IsLoading = false;
        }
    }
}

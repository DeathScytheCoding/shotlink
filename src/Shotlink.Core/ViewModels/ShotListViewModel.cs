using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Import;
using Shotlink.Core.Projects;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model for the shot list panel.
/// Loads Shots from the database, manages clip linking/unlinking, and owns all
/// database access for shots. Status is always derived via <see cref="ShotStatusCalculator"/>.
/// </summary>
public partial class ShotListViewModel : BaseViewModel, IDisposable
{
    private ILogger<ShotListViewModel> _logger;
    private IProjectService? _projectService;
    private readonly PathResolver _pathResolver;
    private DbContextOptions<ProductionContext> _dbOptions = null!;
    private bool _disposed;
    private bool _updatingShots;

    /// <summary>
    /// The production database options (the application's own store). Used as the fallback store
    /// when no project is open. The active project's options override these when a project is open.
    /// </summary>
    public DbContextOptions<ProductionContext> ProductionDbOptions { get; set; } = null!;

    /// <summary>
    /// Gets or sets the context options for the current store. Normally the active project's store,
    /// but falls back to <see cref="ProductionDbOptions"/> when no project is open. Whenever this
    /// changes the shot list is cleared so subsequent reads/writes target the correct store.
    /// </summary>
    public DbContextOptions<ProductionContext> DbOptions
    {
        get => _dbOptions;
        set
        {
            if (_dbOptions is { } previous && !ReferenceEquals(previous, value))
            {
                DisposeRows();
                HasShots = false;
            }

            _dbOptions = value;
        }
    }

    /// <summary>Root for the same project snapshot as <see cref="DbOptions"/>.</summary>
    public string? ProjectRoot { get; set; }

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
    /// Live text of the shot-list search box. Bound two-way from the UI. When null or empty the
    /// shot list shows all shots; otherwise <see cref="FilteredShots"/> is a case-insensitive
    /// filter over <see cref="Shots"/> matching Name or Notes. Stored shot order (<see cref="Shot.Order"/>)
    /// is preserved.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFilteredShots))]
    private string _searchQuery = string.Empty;

    /// <summary>
    /// The shots currently displayed after applying <see cref="SearchQuery"/>. This is the
    /// collection the UI binds to (not <see cref="Shots"/>), so filtering never mutates the
    /// loaded collection or its order.
    /// </summary>
    public ObservableCollection<ShotItemViewModel> FilteredShots { get; } = new();

    /// <summary>
    /// True when at least one shot survives the current search filter. Drives the
    /// "No shots found." empty state. Derived from <see cref="FilteredShots"/>.
    /// </summary>
    public bool HasFilteredShots => FilteredShots.Count > 0;

    /// <summary>
    /// True when shots exist but none match the current search. Drives the "No shots found."
    /// state.
    /// </summary>
    public bool HasShotsAndNoMatches => HasShots && FilteredShots.Count == 0;

    /// <summary>
    /// Statuses currently selected in the shot-list status filter. Empty means "show all
    /// statuses". Written two-way by the dropdown checkboxes (see <see cref="ShowMissing"/>);
    /// ANDs with <see cref="SearchQuery"/> when composing <see cref="FilteredShots"/>.
    /// </summary>
    // Selected statuses for the dropdown. A plain field (not [ObservableProperty]) because the
    // Show{Missing,Incomplete,Complete} accessors add/remove from it and the handler below mutates
    // it directly.
    private readonly ObservableCollection<ShotStatus> _shotStatusFilters = new();

    /// <summary>
    /// True when the Missing status is selected in the filter. Bound two-way from the dropdown;
    /// writing to it adds or removes <see cref="ShotStatus.Missing"/> from <see cref="ShotStatusFilters"/>.
    /// </summary>
    public bool ShowMissing
    {
        get => _shotStatusFilters.Contains(ShotStatus.Missing);
        set
        {
            if (value == _shotStatusFilters.Contains(ShotStatus.Missing))
                return;
            if (value)
                _shotStatusFilters.Add(ShotStatus.Missing);
            else
                _shotStatusFilters.Remove(ShotStatus.Missing);
        }
    }

    /// <summary>
    /// True when the Incomplete status is selected in the filter. Bound two-way from the dropdown;
    /// writing to it adds or removes <see cref="ShotStatus.Incomplete"/> from <see cref="ShotStatusFilters"/>.
    /// </summary>
    public bool ShowIncomplete
    {
        get => _shotStatusFilters.Contains(ShotStatus.Incomplete);
        set
        {
            if (value == _shotStatusFilters.Contains(ShotStatus.Incomplete))
                return;
            if (value)
                _shotStatusFilters.Add(ShotStatus.Incomplete);
            else
                _shotStatusFilters.Remove(ShotStatus.Incomplete);
        }
    }

    /// <summary>
    /// True when the Complete status is selected in the filter. Bound two-way from the dropdown;
    /// writing to it adds or removes <see cref="ShotStatus.Complete"/> from <see cref="ShotStatusFilters"/>.
    /// </summary>
    public bool ShowComplete
    {
        get => _shotStatusFilters.Contains(ShotStatus.Complete);
        set
        {
            if (value == _shotStatusFilters.Contains(ShotStatus.Complete))
                return;
            if (value)
                _shotStatusFilters.Add(ShotStatus.Complete);
            else
                _shotStatusFilters.Remove(ShotStatus.Complete);
        }
    }

    private bool _showMissingMedia;

    /// <summary>
    /// Filter option (V1-04): when true only shots with at least one linked clip whose media file
    /// is missing on disk are shown. ANDs with the status filter and search.
    /// </summary>
    public bool ShowMissingMedia
    {
        get => _showMissingMedia;
        set
        {
            if (_showMissingMedia == value) return;
            _showMissingMedia = value;
            OnPropertyChanged();
            SearchShots();
        }
    }

    /// <summary>
    /// Number of shots with zero linked clips (Missing). Drives the dropdown's "missing" count.
    /// Derived from <see cref="Shots"/>; notifications are raised when the shots collection changes.
    /// </summary>
    public int MissingShotCount => Shots.Count(s => s.ClipCount == 0);

    /// <summary>
    /// Number of shots that are Incomplete (a minimum is set and fewer than that many clips are
    /// linked). Drives the dropdown's "incomplete" count. Derived from <see cref="Shots"/>.
    /// </summary>
    public int IncompleteShotCount => Shots.Count(s => s.ClipCount > 0 &&
        s.MinimumClipsWanted is int min && s.ClipCount < min);

    /// <summary>
    /// Number of shots that are Complete. Drives the dropdown's "complete" count. Derived from
    /// <see cref="Shots"/> using <see cref="ShotStatusCalculator"/> so it matches ShotStatus semantics.
    /// </summary>
    public int CompleteShotCount => Shots.Count(s => ShotStatusCalculator.Calculate(s.ClipCount, s.MinimumClipsWanted) == ShotStatus.Complete);

    /// <summary>
    /// Gets or sets the currently selected shot.
    /// Bound two-way to the shot list selection; used as the target when linking a clip.
    /// </summary>
    [NotifyPropertyChangedFor(nameof(CanSaveEditor))]
    [ObservableProperty]
    private ShotItemViewModel? _selectedShot;

    /// <summary>
    /// Gets a value indicating whether a shot is currently selected so the shot editor's Save
    /// button may be used. Derived from <see cref="SelectedShot"/> so it updates automatically on
    /// selection change.
    /// </summary>
    public bool CanSaveEditor => SelectedShot is not null;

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
    [NotifyPropertyChangedFor(nameof(HasShotsAndNoMatches))]
    private bool _hasShots;

    /// <summary>
    /// Whether each shot row renders its linked clips (with per-clip unlink). The shared shot list
    /// shows clips on the Shot and Link pages; the Transfer page hides them so the left pane lists
    /// shots only and the right pane holds the clips. Bound to the clip <c>ItemsControl</c> on the
    /// <see cref="ShotItemViewModel"/> DataContext, which owns the clip template.
    /// </summary>
    [ObservableProperty]
    private bool _showLinkedClips = true;

    /// <summary>
    /// Initializes a new instance of the <see cref="ShotListViewModel"/> class.
    /// </summary>
    public ShotListViewModel(
        DbContextOptions<ProductionContext> dbOptions,
        ILogger<ShotListViewModel> logger,
        IProjectService? projectService = null,
        PathResolver? pathResolver = null)
    {
        _logger = logger;
        _projectService = projectService;
        _pathResolver = pathResolver ?? new PathResolver();
        ProductionDbOptions = dbOptions;
        DbOptions = dbOptions;

        // Re-apply the status filter whenever a checkbox toggles it (add/remove from the
        // collection). The source-generated On<Prop>Changed does not fire for mutations of an
        // ObservableCollection it wraps, so subscribe to the collection's own event here.
        _shotStatusFilters.CollectionChanged += OnShotStatusFiltersChanged;

        // The per-status counts derive from Shots, so refresh them whenever the collection
        // changes (add/remove during load, or a row's ClipCount changing on link/unlink).
        Shots.CollectionChanged += OnShotsCollectionChanged;
    }

    private void OnShotsCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_updatingShots)
            return;

        RaiseShotCountsChanged();

        // V1-27: every add/remove/clear of Shots re-derives FilteredShots (the list the UI binds to),
        // so newly created/imported shots are visible without toggling a filter. Moves are handled by
        // MoveShotAsync, which moves FilteredShots in step.
        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Move)
            SearchShots();
    }

    private void UpdateShots(Action update)
    {
        _updatingShots = true;
        try
        {
            update();
        }
        finally
        {
            _updatingShots = false;
            RaiseShotCountsChanged();
            SearchShots();
        }
    }

    /// <summary>
    /// UI hook that reveals a file in the OS file manager (selecting it). Null in tests.
    /// </summary>
    public Action<string>? RevealFile { get; set; }

    /// <summary>
    /// Opens the folder containing a linked clip (V1-07). Uses the resolved path (relative hint,
    /// then absolute). When the file cannot be found nothing is opened and a clear status is shown.
    /// </summary>
    /// <returns>True when a location was opened.</returns>
    public async Task<bool> OpenClipFolderAsync(Guid clipId)
    {
        try
        {
            var options = _dbOptions;
            var root = ProjectRoot;
            await using var context = new ProductionContext(options);
            var entry = await context.FileEntries.AsNoTracking().FirstOrDefaultAsync(f => f.Id == clipId);
            if (!ReferenceEquals(options, _dbOptions))
                return false;
            if (entry is null)
            {
                RaiseStatus("Clip not found in this project.", StatusBarSeverity.Warning);
                return false;
            }

            var resolution = _pathResolver.Resolve(entry, root);
            if (!resolution.Exists)
            {
                RaiseStatus($"'{entry.FileName}' is missing, so its folder cannot be opened. Expected at: {resolution.ResolvedPath}", StatusBarSeverity.Warning);
                return false;
            }

            if (RevealFile is null)
                return false;

            RevealFile(resolution.ResolvedPath);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open the folder for clip {ClipId}.", clipId);
            RaiseStatus($"Could not open the clip's folder: {ex.Message}", StatusBarSeverity.Error);
            return false;
        }
    }

    /// <summary>
    /// Raised whenever the set of shot-to-clip links may have changed (load, link, unlink, delete
    /// shot) so the media list can refresh its linked indicators (V1-29).
    /// </summary>
    public event EventHandler? LinksChanged;

    /// <summary>Ids of every media file currently linked to at least one loaded shot.</summary>
    public HashSet<Guid> GetLinkedClipIds()
        => Shots.SelectMany(s => s.LinkedClips).Select(c => c.ClipId).ToHashSet();

    private void RaiseShotCountsChanged()
    {
        OnPropertyChanged(nameof(MissingShotCount));
        OnPropertyChanged(nameof(IncompleteShotCount));
        OnPropertyChanged(nameof(CompleteShotCount));
    }

    private void OnShotStatusFiltersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        => SearchShots();

    /// <summary>
    /// Loads all shots from the database and populates the observable collection.
    /// Resolves linked clip file names in a single query and derives status for display. Each load
    /// captures its project options and root; only the latest generation may update the collection.
    /// </summary>
    [RelayCommand]
    public async Task LoadShotsAsync()
    {
        var generation = Interlocked.Increment(ref _loadGeneration);
        IsLoading = true;

        try
        {
            var options = _dbOptions;
            var projectRoot = ProjectRoot;
            await using var context = new ProductionContext(options);

            // Read-only load: AsNoTracking keeps this a pure projection for the UI. Status is
            // derived for display, but reviewing a project must not mutate its stored data.
            var shots = await context.Shots
                .AsNoTracking()
                .Include(s => s.Clips)
                .OrderBy(s => s.Order)
                .ThenBy(s => s.CreatedAt)
                .ToListAsync();

            // Resolve file names for every linked clip in one query.
            var clipIds = shots.SelectMany(s => s.Clips).Select(sc => sc.ClipId).Distinct().ToList();
            var entryLookup = (await context.FileEntries
                .AsNoTracking()
                .Where(fe => clipIds.Contains(fe.Id))
                .ToListAsync())
                .ToDictionary(fe => fe.Id);

            if (generation != Volatile.Read(ref _loadGeneration))
                return;

            // Derive status for display without modifying the stored project.
            foreach (var shot in shots)
                shot.Status = ShotStatusCalculator.Calculate(shot.Clips.Count, shot.MinimumClipsWanted);

            var linkedClipsById = await Task.Run(() => entryLookup.ToDictionary(
                pair => pair.Key, pair => CreateLinkedClip(pair.Value, projectRoot)));
            if (generation != Volatile.Read(ref _loadGeneration))
                return;

            // Rebuild the collection on the caller's context (UI thread when called from UI).
            UpdateShots(() =>
            {
                DisposeRows();
                foreach (var shot in shots)
                {
                    var linkedClips = shot.Clips
                        .Select(sc => linkedClipsById.TryGetValue(sc.ClipId, out var linkedClip)
                            ? linkedClip
                            : new LinkedClip(sc.ClipId, string.Empty))
                        .ToList();

                    Shots.Add(new ShotItemViewModel(shot, linkedClips, this));
                }
            });
            LinksChanged?.Invoke(this, EventArgs.Empty);

            HasShots = shots.Count > 0;
            RaiseStatus(shots.Count > 0
                ? $"Loaded {shots.Count} shot(s)."
                : "No shots yet.");
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _loadGeneration))
                return;
            _logger.LogError(ex, "Failed to load shots from the database.");
            // Do NOT rethrow: the caller (InitializeAsync / SetProjectSessionAsync) awaits this
            // directly, and a throw would abort a project switch and crash the UI. Log the detail
            // and surface a readable error through the transient-status channel instead.
            RaiseStatus($"Failed to load shots: {ex.Message}", StatusBarSeverity.Error);
        }
        finally
        {
            if (generation == Volatile.Read(ref _loadGeneration))
                IsLoading = false;
        }
    }

    /// <summary>
    /// Clears the shot collection without touching the database. Used when no project is open so
    /// the shot list does not accidentally load the production database's seed data.
    /// </summary>
    public void ClearShots()
    {
        Interlocked.Increment(ref _loadGeneration);
        DisposeRows();
        SelectedShot = null;
        IsLoading = false;
        HasShots = false;
        LinksChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Disposes the shot rows this view model created so their parent-event subscriptions are
    /// released. The parent owns the lifecycle of the rows it constructs.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        DisposeRows();

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Disposes every shot row currently in the collection so their parent-event subscriptions
    /// are released, then empties the collection. Every path that replaces the collection must
    /// go through this so discarded rows cannot be retained by the parent's
    /// <see cref="INotifyPropertyChanged.PropertyChanged"/> event.
    /// </summary>
    private void DisposeRows()
    {
        foreach (var shot in Shots)
            shot.Dispose();
        Shots.Clear();
    }

    /// <summary>
    /// Rebuilds <see cref="FilteredShots"/> from <see cref="Shots"/> using <see cref="SearchQuery"/>
    /// and the selected status filter. The status filter runs first and short-circuits (no status
    /// selected keeps every shot); the two filters AND together. Case-insensitive match on Name, Notes or any linked clip file name; stored shot order is preserved. Called on every SearchQuery change, on every
    /// status-filter toggle, and after every link/unlink. Also refreshes each visible row's
    /// move-up/move-down availability.
    /// </summary>
    [RelayCommand]
    private void SearchShots()
    {
        var query = (SearchQuery ?? string.Empty).Trim();
        var statusFilters = _shotStatusFilters; // snapshot for consistency during the loop
        var selected = SelectedShot;
        FilteredShots.Clear();

        foreach (var shot in Shots)
        {
            shot.MatchedClipNames = null;

            // Status filter: keep the shot only if no status is selected, or its status is selected.
            bool statusOk = statusFilters.Count == 0
                || (ShotStatusCalculator.Calculate(shot.ClipCount, shot.MinimumClipsWanted) is ShotStatus st
                    && statusFilters.Contains(st));
            if (!statusOk)
                continue;

            if (_showMissingMedia && !shot.HasMissingMedia && !shot.HasBlockedMedia && !shot.HasAmbiguousMedia)
                continue;

            // Search filter: keep the shot only when there is no query, or it matches Name/Notes.
            if (query.Length > 0)
            {
                bool nameMatches = (shot.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
                bool notesMatches = (shot.Notes ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
                // V1-02: a shot also matches when any of its linked clip file names matches.
                var matchedClips = shot.LinkedClips
                    .Where(c => (c.FileName ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase))
                    .Select(c => c.FileName)
                    .ToList();
                bool clipMatches = matchedClips.Count > 0;
                shot.MatchedClipNames = clipMatches ? string.Join(", ", matchedClips) : null;
                if (!nameMatches && !notesMatches && !clipMatches)
                    continue;
            }

            FilteredShots.Add(shot);
        }

        RefreshMoveState();

        // Rebuilding the list makes the ListBox drop its selection; restore it when still visible.
        if (selected is not null && FilteredShots.Contains(selected))
            SelectedShot = selected;
        OnPropertyChanged(nameof(HasFilteredShots));
        OnPropertyChanged(nameof(HasShotsAndNoMatches));
    }

    partial void OnSearchQueryChanged(string? oldValue, string newValue) => SearchShots();

    /// <summary>
    /// Sets each visible row's <see cref="ShotItemViewModel.CanMoveUp"/>/<see cref="ShotItemViewModel.CanMoveDown"/>
    /// from its position in <see cref="FilteredShots"/>: the first visible row cannot move up and
    /// the last cannot move down. Rows hidden by a filter keep their previous (unused) values.
    /// </summary>
    private void RefreshMoveState()
    {
        for (var i = 0; i < FilteredShots.Count; i++)
        {
            FilteredShots[i].CanMoveUp = i > 0;
            FilteredShots[i].CanMoveDown = i < FilteredShots.Count - 1;
        }
    }

    /// <summary>
    /// Moves a shot one position up (<paramref name="delta"/> = -1) or down (+1) relative to its
    /// visible neighbor and persists the new order. With no filter active this swaps adjacent shots;
    /// with a filter active the shot takes the position of the next visible shot (hidden shots in
    /// between shift by one). Every shot's <see cref="Shot.Order"/> is rewritten as a gap-free
    /// 0..N-1 sequence in a single save. Rejected (no change) at the top/bottom of the visible list.
    /// </summary>
    /// <param name="shotId">The shot to move.</param>
    /// <param name="delta">-1 to move up, +1 to move down.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> MoveShotAsync(Guid shotId, int delta)
    {
        if (delta != -1 && delta != 1)
            return (false, "Invalid move.");

        var visibleIndex = -1;
        for (var i = 0; i < FilteredShots.Count; i++)
        {
            if (FilteredShots[i].ShotId == shotId)
            {
                visibleIndex = i;
                break;
            }
        }

        if (visibleIndex < 0)
            return (false, "Shot not found.");

        var neighborIndex = visibleIndex + delta;
        if (neighborIndex < 0 || neighborIndex >= FilteredShots.Count)
            return (false, delta < 0 ? "Shot is already first." : "Shot is already last.");

        var shotVm = FilteredShots[visibleIndex];
        var neighborVm = FilteredShots[neighborIndex];
        var from = Shots.IndexOf(shotVm);
        var to = Shots.IndexOf(neighborVm);
        if (from < 0 || to < 0)
            return (false, "Shot not found.");

        try
        {
            // New full ordering: the moved shot takes the neighbor's position.
            var ids = Shots.Select(s => s.ShotId).ToList();
            ids.RemoveAt(from);
            ids.Insert(to, shotId);

            var operationOptions = _dbOptions;
            await using var context = new ProductionContext(operationOptions);
            var entities = await context.Shots.Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
            for (var i = 0; i < ids.Count; i++)
            {
                if (entities.TryGetValue(ids[i], out var entity))
                    entity.Order = i;
            }

            await context.SaveChangesAsync();
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Moved the shot in the previous project.");
            _projectService?.MarkDirty();

            // Reorder in memory without rebuilding the collections, then keep the selection (the
            // ListBox may drop it while an item is moved).
            var selected = SelectedShot;
            Shots.Move(from, to);
            FilteredShots.Move(visibleIndex, neighborIndex);
            RefreshMoveState();
            SelectedShot = selected;

            return (true, $"Moved '{shotVm.Name}' {(delta < 0 ? "up" : "down")}.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to move shot {ShotId}.", shotId);
            return (false, $"Error moving shot: {ex.Message}");
        }
    }

    /// <summary>
    /// Returns the next shot <see cref="Shot.Order"/> value (max + 1, or 0 when there are none) so
    /// newly created or imported shots append to the end of the list.
    /// </summary>
    private static async Task<int> NextShotOrderAsync(ProductionContext context)
        => ((await context.Shots.Select(s => (int?)s.Order).MaxAsync()) ?? -1) + 1;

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
        var operationOptions = _dbOptions;
        var projectRoot = ProjectRoot;
        await using var context = new ProductionContext(operationOptions);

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
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Linked the clip in the previous project.");

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            // Update the in-memory view model to reflect the new clip count and status.
            var shotVm = Shots.FirstOrDefault(s => s.ShotId == shotId);
            if (shotVm is not null)
            {
                shotVm.ClipCount = newCount;
                shotVm.Status = shot.Status;
                shotVm.LinkedClips.Add(CreateLinkedClip(fileEntry,
                    projectRoot));

                // The per-status counts derive from the shots collection; the row's ClipCount
                // change above doesn't fire Shots.CollectionChanged, so notify explicitly.
                RaiseShotCountsChanged();

                // Re-run the status/name filter so the shot moves in/out of the visible list.
                SearchShots();
            }

            LinksChanged?.Invoke(this, EventArgs.Empty);
            return (true, $"Linked '{fileEntry.FileName}' to '{shot.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to link clip {ClipId} to shot {ShotId}.", clipId, shotId);
            return (false, $"Error linking clip: {ex.Message}");
        }
    }

    private LinkedClip CreateLinkedClip(FileEntry entry, string? projectRoot)
    {
        var isMissing = entry.IsMissing(projectRoot, _pathResolver);
        return new LinkedClip(entry.Id, entry.FileName, isMissing, entry.IsAccessBlocked, entry.IsAmbiguous);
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
        var operationOptions = _dbOptions;
        await using var context = new ProductionContext(operationOptions);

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
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Unlinked the clip in the previous project.");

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

                // The per-status counts derive from the shots collection; the row's ClipCount
                // change above doesn't fire Shots.CollectionChanged, so notify explicitly.
                RaiseShotCountsChanged();

                // Re-run the status/name filter so the shot moves in/out of the visible list.
                SearchShots();
            }

            LinksChanged?.Invoke(this, EventArgs.Empty);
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
        var operationOptions = _dbOptions;
        await using var context = new ProductionContext(operationOptions);

        try
        {
            if (minimumClipsWanted is not null && minimumClipsWanted < 0)
                return (false, "Minimum clips wanted must be zero or greater.");

            var shot = new Shot
            {
                Name = name,
                Notes = notes,
                Status = ShotStatus.Missing,
                MinimumClipsWanted = minimumClipsWanted,
                Order = await NextShotOrderAsync(context)
            };

            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Created the shot in the previous project.");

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
    /// Imports shots from a CSV file (columns: name, notes, minimum clips) and appends them below
    /// the existing shots in CSV order. Duplicate names (already present or repeated in the file) are
    /// skipped. Persists all new shots in a single transaction, then appends their view models.
    /// Returns (success, message). Success is false only for a fatal failure (file/parse/DB); individual
    /// skipped duplicates do not make the call fail.
    /// </summary>
    /// <param name="csvPath">The path to the CSV file to import.</param>
    /// <returns>A tuple indicating success and a user-facing message.</returns>
    public async Task<(bool Success, string Message)> ImportShotsFromCsvAsync(string csvPath,
        CancellationToken cancellationToken = default)
    {
        var operationOptions = _dbOptions;
        await using var context = new ProductionContext(operationOptions);

        try
        {
            var fileInfo = new FileInfo(csvPath);
            if (!fileInfo.Exists)
                return (false, "The CSV file could not be found.");
            if (fileInfo.Length > CsvShotImporter.MaxInputCharacters * 4L)
                return (false, $"The CSV exceeds the supported limit of {CsvShotImporter.MaxInputCharacters:N0} characters.");

            using var reader = new StreamReader(csvPath);
            var buffer = new char[8192];
            var content = new System.Text.StringBuilder();
            int read;
            while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                if (content.Length + read > CsvShotImporter.MaxInputCharacters)
                    return (false, $"The CSV exceeds the supported limit of {CsvShotImporter.MaxInputCharacters:N0} characters.");
                content.Append(buffer, 0, read);
            }
            var (rows, parseError) = await Task.Run(
                () => CsvShotImporter.Parse(content.ToString(), cancellationToken: cancellationToken), cancellationToken);
            if (parseError is not null)
                return (false, parseError);

            if (rows.Count == 0)
                return (false, "The CSV file contains no shots to import.");

            // Load existing names once to enforce dedupe (already-present + within-file).
            var existingNames = (await context.Shots.Select(s => s.Name).ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var toAdd = new List<CsvShotRow>();
            var skipped = 0;
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (existingNames.Contains(row.Name))
                {
                    skipped++;
                    continue;
                }

                existingNames.Add(row.Name); // prevent duplicates within the CSV
                toAdd.Add(row);
            }

            if (toAdd.Count == 0)
                return (true, $"All {rows.Count} shot(s) were duplicates; nothing imported.");

            var created = new List<Shot>();
            var nextOrder = await NextShotOrderAsync(context);
            foreach (var row in toAdd)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var minimum = ParseMinimum(row.RawMinimum);
                var shot = new Shot
                {
                    Name = row.Name,
                    Notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes,
                    Status = ShotStatus.Missing,
                    MinimumClipsWanted = minimum,
                    Order = nextOrder++
                };
                context.Shots.Add(shot);
                created.Add(shot);
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (false, "The project changed before the CSV import completed.");
            await context.SaveChangesAsync(cancellationToken);
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Imported shots into the previous project.");
            _projectService?.MarkDirty();

            // Append view models in CSV order (after existing shots).
            UpdateShots(() =>
            {
                foreach (var shot in created)
                    Shots.Add(new ShotItemViewModel(shot, Enumerable.Empty<LinkedClip>(), this));
            });
            HasShots = true;

            var message = skipped > 0
                ? $"Imported {created.Count} shot(s); skipped {skipped} duplicate(s)."
                : $"Imported {created.Count} shot(s).";
            return (true, message);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, "CSV import cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to import shots from '{CsvPath}'.", csvPath);
            return (false, $"Error importing shots: {ex.Message}");
        }
    }

    /// <summary>
    /// Parses an optional minimum-clip value from a CSV field. The CSV parser already rejects
    /// non-negative, non-numeric, or overflowing minimums as import errors, so any non-null
    /// value here is a validated non-negative integer. Empty/whitespace is null (no minimum).
    /// </summary>
    private static int? ParseMinimum(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return int.TryParse(raw.Trim(), out var parsed) && parsed >= 0 ? parsed : (int?)null;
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
        var operationOptions = _dbOptions;
        await using var context = new ProductionContext(operationOptions);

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
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return (true, "Updated the shot in the previous project.");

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

    /// <summary>
    /// Deletes a shot and all of its linked clips (the Shot→ShotClip relationship cascades on
    /// delete). The shot is removed from the in-memory collection and the active project is marked
    /// dirty. Returns a tuple indicating success and a user-facing message.
    /// </summary>
    /// <param name="shotId">The shot's ID.</param>
    public async Task DeleteShotAsync(Guid shotId)
    {
        var operationOptions = _dbOptions;
        await using var context = new ProductionContext(operationOptions);

        try
        {
            var shot = await context.Shots.FirstOrDefaultAsync(s => s.Id == shotId);
            if (shot is null)
            {
                RaiseStatus("Shot not found.");
                return;
            }

            context.Shots.Remove(shot);
            await context.SaveChangesAsync();
            if (!ReferenceEquals(operationOptions, _dbOptions))
                return;

            // Mark the active project dirty so the UI can prompt to save.
            _projectService?.MarkDirty();

            var shotItem = Shots.FirstOrDefault(s => s.ShotId == shotId);
            if (shotItem is not null)
            {
                shotItem.Dispose();
                Shots.Remove(shotItem);
            }
            HasShots = Shots.Count > 0;
            LinksChanged?.Invoke(this, EventArgs.Empty);

            // Keep a selection when possible so the shot list never ends up empty after a delete.
            if (Shots.Count > 0)
                SelectedShot = Shots.First();

            RaiseStatus($"Deleted shot '{shot.Name}'.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete shot '{ShotId}'.", shotId);
            RaiseStatus($"Error deleting shot: {ex.Message}");
        }
    }
}

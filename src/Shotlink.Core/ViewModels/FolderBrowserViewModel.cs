using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model for the folder browser panel.
/// Manages folder scanning and exposes discovered FileEntry records.
/// </summary>
public partial class FolderBrowserViewModel : BaseViewModel
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<FolderBrowserViewModel> _logger;
    private IFileScannerService? _scanner;

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderBrowserViewModel"/> class.
    ///
    /// The folder browser no longer receives the file scanner from <see cref="MainWindowViewModel"/>
    /// (that surface was removed). Instead it holds the application's DI container and resolves the
    /// stateless <see cref="IFileScannerService"/> lazily — only when a scan actually runs — so the
    /// view model stays constructible outside of a running application (e.g. in unit tests).
    /// </summary>
    public FolderBrowserViewModel(IServiceProvider serviceProvider, ILogger<FolderBrowserViewModel> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <summary>
    /// Lazily resolves the stateless <see cref="IFileScannerService"/> from the application's DI
    /// container. Resolving on demand (rather than in the constructor) keeps the Core view model
    /// constructible in isolation, where no service provider is available.
    /// </summary>
    private IFileScannerService Scanner =>
        _scanner ??= _serviceProvider.GetService<IFileScannerService>()
            ?? throw new InvalidOperationException(
                "IFileScannerService was not registered in the application's DI container.");

    /// <summary>
    /// Cancellation token for the in-progress scan. <see langword="null"/> when no scan is running.
    /// </summary>
    private CancellationTokenSource? _scanCts;
    private int _projectLoadGeneration;

    /// <summary>
    /// Gets or sets the current folder path being browsed.
    /// </summary>
    [ObservableProperty]
    private string _currentFolderPath = string.Empty;

    /// <summary>
    /// Gets the observable collection of scanned file entries for UI binding.
    /// </summary>
    public ObservableCollection<FileEntry> ScannedFiles { get; } = new();

    /// <summary>
    /// Gets or sets the currently selected scanned file (clip).
    /// Bound two-way to the file list selection; used as the source when linking a clip to a shot.
    /// </summary>
    [ObservableProperty]
    private FileEntry? _selectedFile;

    /// <summary>
    /// Gets or sets a value indicating whether a scan is currently in progress.
    /// </summary>
    [ObservableProperty]
    private bool _isScanning;

    /// <summary>
    /// Gets or sets the folder path text for the input box.
    /// </summary>
    [ObservableProperty]
    private string _folderPathInput = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether the scanned files collection has items.
    /// Used to show/hide the empty-state placeholder.
    /// </summary>
    [ObservableProperty]
    private bool _hasFiles;

    /// <summary>
    /// Gets or sets a value indicating whether a scan can be started (not currently scanning).
    /// </summary>
    [ObservableProperty]
    private bool _canScan = true;

    /// <summary>Loads the media entries persisted in the active project and marks unavailable paths.</summary>
    public async Task LoadProjectFilesAsync(
        DbContextOptions<ProductionContext> databaseOptions,
        string? projectRoot)
    {
        var generation = Interlocked.Increment(ref _projectLoadGeneration);
        var options = databaseOptions;
        var root = projectRoot;
        Volatile.Read(ref _scanCts)?.Cancel();
        try
        {
            var entries = await Scanner.LoadFilesAsync(options, root);
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            ReplaceScannedFiles(entries);
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            _logger.LogError(ex, "Failed to load media entries from the active project.");
            RaiseStatus($"Could not load project media: {ex.Message}");
        }
    }

    /// <summary>Clears the in-memory media list when no project is active.</summary>
    public void ClearProjectFiles()
    {
        Interlocked.Increment(ref _projectLoadGeneration);
        Volatile.Read(ref _scanCts)?.Cancel();
        ReplaceScannedFiles(Array.Empty<FileEntry>());
    }

    /// <summary>Adds selected video files to the active project and persists their metadata.</summary>
    public async Task AddVideoFilesAsync(
        IReadOnlyList<string> filePaths,
        string? projectRoot,
        DbContextOptions<ProductionContext> databaseOptions)
    {
        if (filePaths.Count == 0)
            return;

        if (_scanCts is not null)
        {
            RaiseStatus("Wait for the current media scan to finish first.");
            return;
        }

        var myCts = new CancellationTokenSource();
        var generation = Volatile.Read(ref _projectLoadGeneration);
        _scanCts = myCts;
        IsScanning = true;
        CanScan = false;
        RaiseStatus("Adding media files...");

        try
        {
            var result = await Task.Run(
                () => Scanner.ScanFilesAsync(
                    filePaths, myCts.Token, projectRoot, databaseOptions, ScanMode.Add),
                myCts.Token);
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await Scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            ReplaceScannedFiles(entries);

            // Surface the outcome with the right severity: a genuine add is a normal message, but
            // a scan that only refreshed files already in the project is a warning the user should
            // see (it was a no-op add, not an addition).
            if (result.NewEntries.Count > 0)
            {
                RaiseStatus($"Added {result.NewEntries.Count} media file(s) to the project.");
            }
            else if (result.AlreadyPresentIds.Count > 0)
            {
                RaiseStatus(
                    $"These media files are already in this project. {result.AlreadyPresentIds.Count} not re-added.",
                    StatusBarSeverity.Warning);
            }
            else
            {
                RaiseStatus("No supported video files were selected.");
            }

            var probeSummary = FormatProbeOutcomeSummary(result);
            if (!string.IsNullOrEmpty(probeSummary))
                RaiseStatus(probeSummary, StatusBarSeverity.Warning);
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _projectLoadGeneration))
                RaiseStatus("Adding media files was cancelled.");
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            _logger.LogError(ex, "Failed to add selected media files.");
            RaiseStatus($"Could not add media files: {ex.Message}");
        }
        finally
        {
            var previous = Interlocked.CompareExchange(ref _scanCts, null, myCts);
            if (ReferenceEquals(previous, myCts))
            {
                myCts.Dispose();
                IsScanning = false;
                CanScan = true;
            }
        }
    }

    /// <summary>
    /// Refreshes the stored media metadata (duration, dimensions, codec) for the files that are
    /// already in the active project. This is intentionally distinct from <see cref="AddVideoFilesAsync"/>
    /// — it never adds new files, it only re-reads ffprobe metadata for existing ones.
    /// </summary>
    public async Task RefreshMetadataAsync(string? projectRoot, DbContextOptions<ProductionContext> databaseOptions,
        IReadOnlyCollection<Guid>? onlyIds = null)
    {
        if (_scanCts is not null)
        {
            RaiseStatus("Wait for the current media scan to finish first.");
            return;
        }

        // Only refresh files that are already in the active project; the scan skips anything not
        // already present in refresh mode.
        var filePaths = ScannedFiles
            .Where(entry => !entry.IsUnavailable)
            .Where(entry => onlyIds is null || onlyIds.Contains(entry.Id))
            .Select(entry => entry.FilePath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToList();

        if (filePaths.Count == 0)
        {
            RaiseStatus("There are no media files in this project to refresh.");
            return;
        }

        var myCts = new CancellationTokenSource();
        var generation = Volatile.Read(ref _projectLoadGeneration);
        _scanCts = myCts;
        IsScanning = true;
        CanScan = false;
        RaiseStatus("Refreshing media metadata...");

        try
        {
            var result = await Task.Run(
                () => Scanner.ScanFilesAsync(
                    filePaths, myCts.Token, projectRoot, databaseOptions, ScanMode.Refresh),
                myCts.Token);
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await Scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            var staleMetadataIds = result.StaleMetadataIds.ToHashSet();
            foreach (var entry in entries)
                entry.IsMetadataStale = staleMetadataIds.Contains(entry.Id);
            ReplaceScannedFiles(entries);

            var refreshSummary = result.StaleMetadataIds.Count == 0
                ? $"Measured metadata for {result.MetadataMeasuredIds.Count} media file(s)."
                : $"Measured metadata for {result.MetadataMeasuredIds.Count} file(s); retained previous values for {result.StaleMetadataIds.Count} unchanged file(s) because FFprobe was unavailable or failed.";
            RaiseStatus(refreshSummary);
            var probeSummary = FormatProbeOutcomeSummary(result);
            if (!string.IsNullOrEmpty(probeSummary))
                RaiseStatus(probeSummary, StatusBarSeverity.Warning);
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _projectLoadGeneration))
                RaiseStatus("Metadata refresh was cancelled.");
        }
        catch (Exception ex)
        {
            if (generation != Volatile.Read(ref _projectLoadGeneration))
                return;
            _logger.LogError(ex, "Failed to refresh media metadata.");
            RaiseStatus($"Could not refresh media metadata: {ex.Message}");
        }
        finally
        {
            var previous = Interlocked.CompareExchange(ref _scanCts, null, myCts);
            if (ReferenceEquals(previous, myCts))
            {
                myCts.Dispose();
                IsScanning = false;
                CanScan = true;
            }
        }
    }

    private void ReplaceScannedFiles(IEnumerable<FileEntry> entries)
    {
        ScannedFiles.Clear();
        foreach (var entry in entries)
        {
            entry.IsLinked = _linkedClipIds.Contains(entry.Id);
            ScannedFiles.Add(entry);
        }

        HasFiles = ScannedFiles.Count > 0;
        SelectedFile = null;
        ApplyFileFilter();
    }

    private static string FormatProbeOutcomeSummary(FileScanResult result)
    {
        var descriptions = result.ProbeOutcomes.Values
            .Where(outcome => outcome != ProbeOutcome.Succeeded)
            .GroupBy(outcome => outcome)
            .OrderBy(group => group.Key)
            .Select(group => group.Key switch
            {
                ProbeOutcome.Unavailable => $"FFprobe unavailable for {group.Count()} file(s)",
                ProbeOutcome.TimedOut => $"FFprobe timed out for {group.Count()} file(s)",
                ProbeOutcome.InvalidOutput => $"FFprobe returned invalid output for {group.Count()} file(s)",
                ProbeOutcome.Failed => $"FFprobe failed for {group.Count()} file(s)",
                _ => string.Empty,
            })
            .Where(description => !string.IsNullOrEmpty(description))
            .ToArray();

        return string.Join("; ", descriptions);
    }

    private HashSet<Guid> _linkedClipIds = new();

    /// <summary>
    /// Supplies the ids of media files linked to any shot and updates every row's
    /// <see cref="FileEntry.IsLinked"/> indicator (V1-29). Re-applies the linked/unlinked filter.
    /// </summary>
    public void SetLinkedClipIds(IEnumerable<Guid> linkedIds)
    {
        _linkedClipIds = linkedIds.ToHashSet();
        foreach (var entry in ScannedFiles)
            entry.IsLinked = _linkedClipIds.Contains(entry.Id);
        ApplyFileFilter();
    }

    /// <summary>The media files shown in the list after the search and linked/unlinked filters (V1-30).</summary>
    public ObservableCollection<FileEntry> FilteredFiles { get; } = new();

    /// <summary>Case-insensitive file-name search over the media list.</summary>
    [ObservableProperty]
    private string _mediaSearchQuery = string.Empty;

    partial void OnMediaSearchQueryChanged(string value) => ApplyFileFilter();

    private bool _showLinked;
    private bool _showUnlinked;

    /// <summary>Filter: include linked media files. With neither option checked, all files show.</summary>
    public bool ShowLinked
    {
        get => _showLinked;
        set { if (_showLinked == value) return; _showLinked = value; OnPropertyChanged(); ApplyFileFilter(); }
    }

    /// <summary>Filter: include unlinked media files. With neither option checked, all files show.</summary>
    public bool ShowUnlinked
    {
        get => _showUnlinked;
        set { if (_showUnlinked == value) return; _showUnlinked = value; OnPropertyChanged(); ApplyFileFilter(); }
    }

    /// <summary>True when files exist but none match the search/filter.</summary>
    public bool HasFilesAndNoMatches => HasFiles && FilteredFiles.Count == 0;

    private void ApplyFileFilter()
    {
        var query = (MediaSearchQuery ?? string.Empty).Trim();
        var selected = SelectedFile;
        FilteredFiles.Clear();
        foreach (var entry in ScannedFiles)
        {
            // Linked/unlinked: nothing or both checked = no restriction.
            if (ShowLinked != ShowUnlinked && entry.IsLinked != ShowLinked)
                continue;
            if (query.Length > 0 && !entry.FileName.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            FilteredFiles.Add(entry);
        }

        if (selected is not null && FilteredFiles.Contains(selected))
            SelectedFile = selected;
        OnPropertyChanged(nameof(HasFilesAndNoMatches));
    }

    /// <summary>
    /// Removes a media file from the project (V1-31): deletes its shot links explicitly (the
    /// FileEntry to ShotClip relationship is Restrict), then the FileEntry row. Never touches the
    /// file on disk. Returns the number of shot links removed, or -1 when the file was not found.
    /// </summary>
    public async Task<int> RemoveFileAsync(Guid fileId, DbContextOptions<ProductionContext> databaseOptions)
    {
        await using var context = new ProductionContext(databaseOptions);
        var entry = await context.FileEntries.FirstOrDefaultAsync(f => f.Id == fileId);
        if (entry is null)
            return -1;

        var links = await context.ShotClips.Where(sc => sc.ClipId == fileId).ToListAsync();
        context.ShotClips.RemoveRange(links);
        context.FileEntries.Remove(entry);
        await context.SaveChangesAsync();

        var row = ScannedFiles.FirstOrDefault(f => f.Id == fileId);
        if (row is not null)
        {
            if (ReferenceEquals(SelectedFile, row))
                SelectedFile = null;
            ScannedFiles.Remove(row);
        }

        HasFiles = ScannedFiles.Count > 0;
        ApplyFileFilter();
        return links.Count;
    }
 
     /// <summary>
     /// Cancels the in-progress scan, if any. Thread-safe: a concurrent re-entry guard
     /// invocation is also routed through here. Raises a "Scan cancelled." status so the
     /// consolidated status bar reports the outcome.
     /// </summary>
     [RelayCommand(CanExecute = nameof(CanCancel))]
     public async Task CancelScanAsync()
    {
        var cts = Interlocked.Exchange(ref _scanCts, null);
        if (cts is null)
        {
            return;
        }

        IsScanning = false;
        CanScan = true;
        RaiseStatus("Scan cancelled.");

        try
        {
            cts.Cancel();
        }
        catch
        {
            // Cancel() may throw if already cancelled; nothing further to do.
        }
        finally
        {
            cts.Dispose();
        }
    }

    /// <summary>
    /// Gets a value indicating whether a scan is currently cancellable.
    /// </summary>
    private bool CanCancel() => _scanCts is not null;
}

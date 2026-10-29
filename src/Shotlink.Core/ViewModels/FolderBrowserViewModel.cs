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
        try
        {
            var entries = await Scanner.LoadFilesAsync(databaseOptions, projectRoot);
            ReplaceScannedFiles(entries);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load media entries from the active project.");
            RaiseStatus($"Could not load project media: {ex.Message}");
        }
    }

    /// <summary>Clears the in-memory media list when no project is active.</summary>
    public void ClearProjectFiles() => ReplaceScannedFiles(Array.Empty<FileEntry>());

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
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await Scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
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
        }
        catch (OperationCanceledException)
        {
            RaiseStatus("Adding media files was cancelled.");
        }
        catch (Exception ex)
        {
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
    public async Task RefreshMetadataAsync(string? projectRoot, DbContextOptions<ProductionContext> databaseOptions)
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
            .Select(entry => entry.FilePath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .ToList();

        if (filePaths.Count == 0)
        {
            RaiseStatus("There are no media files in this project to refresh.");
            return;
        }

        var myCts = new CancellationTokenSource();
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
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await Scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
            ReplaceScannedFiles(entries);

            RaiseStatus(
                $"Refreshed metadata for {result.AlreadyPresentIds.Count} media file(s).");
        }
        catch (OperationCanceledException)
        {
            RaiseStatus("Metadata refresh was cancelled.");
        }
        catch (Exception ex)
        {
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
            ScannedFiles.Add(entry);

        HasFiles = ScannedFiles.Count > 0;
        SelectedFile = null;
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

using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model for the folder browser panel.
/// Manages folder scanning and exposes discovered FileEntry records.
/// </summary>
public partial class FolderBrowserViewModel : BaseViewModel
{
    private readonly IFileScannerService _scanner;
    private readonly ILogger<FolderBrowserViewModel> _logger;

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

    /// <summary>
    /// Initializes a new instance of the <see cref="FolderBrowserViewModel"/> class.
    /// </summary>
    public FolderBrowserViewModel(IFileScannerService scanner, ILogger<FolderBrowserViewModel> logger)
    {
        _scanner = scanner;
        _logger = logger;
    }

    /// <summary>
    /// Scans the specified folder for video files and populates the ScannedFiles collection.
    /// Runs the scan off the UI thread and updates the collection on the UI thread.
    /// A second invocation while a scan is in progress does not launch a concurrent scan; it
    /// cancels the current scan. The scan's <see cref="CancellationToken"/> is threaded through
    /// to the scanner so cancellation is honored in enumeration and between per-file steps.
    /// </summary>
    [RelayCommand]
    public async Task ScanFolderAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            RaiseStatus("Please enter a folder path.");
            return;
        }

        // Re-entry guard: a second invocation cancels the in-progress scan instead of
        // launching a concurrent one.
        if (_scanCts is not null)
        {
            await CancelScanAsync();
            return;
        }

        // Capture a local reference so the finally block can prove ownership: only the scan
        // that installed this exact CTS may dispose it. This prevents a finishing scan from
        // disposing a later scan's CTS after CancelScanAsync cleared _scanCts.
        var myCts = new CancellationTokenSource();
        _scanCts = myCts;
        IsScanning = true;
        CanScan = false;
        RaiseStatus("Scanning...");
        CurrentFolderPath = path;

        var token = _scanCts.Token;

        try
        {
            // Run the scan on a background thread to avoid blocking the UI.
            var result = await Task.Run(() =>
                _scanner.ScanFolderAsync(path, token), token);

            // The scan was cancelled after the await returned (e.g. by the re-entry guard
            // or CancelScan before the scanner unwound). Bail out so we don't clobber the
            // cancel status with a completion status. The finally block still owns the reset.
            if (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }

            // Update the observable collection (this runs back on the UI thread
            // because we awaited, which marshals back to the captured SynchronizationContext).
            ScannedFiles.Clear();
            foreach (var entry in result.NewEntries)
            {
                ScannedFiles.Add(entry);
            }

            HasFiles = result.NewEntries.Count > 0;
            RaiseStatus(HasFiles
                ? $"Found {result.NewEntries.Count} file(s)."
                : "Scan complete — no video files found.");
        }
        catch (OperationCanceledException)
        {
            // The scan was cancelled by the re-entry guard or CancelScan.
            RaiseStatus("Scan cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Folder scan failed for {FolderPath}.", path);

            // Surface the full exception (message, inner exception, and stack trace) so
            // database or scanner failures are diagnosable directly from the UI.
            RaiseStatus($"Scan failed: {ex}");
        }
        finally
        {
            // Only reset state and dispose when _scanCts still holds THIS scan's CTS. The
            // compare-and-swap atomically swaps in null and returns the previous value; if it
            // isn't our local CTS, another caller (a later scan's install, or CancelScanAsync)
            // already owns the reset. Claiming nothing here avoids the race where a finishing
            // scan disposes a later scan's CTS, which would leave the new scan uncancellable
            // and let a subsequent click start a concurrent scan.
            var previous = Interlocked.CompareExchange(ref _scanCts, null, myCts);
            if (ReferenceEquals(previous, myCts))
            {
                previous!.Dispose();
                IsScanning = false;
                CanScan = true;
            }
        }
    }
 
     /// <summary>
     /// Scans the specified folder and populates the relative-hint on each persisted FileEntry so
     /// the clip resolves relative to the project file even if the project (with its media) is
     /// moved. The scan runs off the UI thread. <paramref name="projectRoot"/> is the project's
     /// directory; when null/empty the scan still runs but cannot stamp a portable relative hint.
     /// </summary>
     public async Task ScanFolderWithHintAsync(
         string path,
         string? projectRoot,
         DbContextOptions<ProductionContext>? databaseOptions = null)
     {
         if (string.IsNullOrWhiteSpace(path))
         {
             RaiseStatus("Please enter a folder path.");
             return;
         }
 
         // Re-entry guard: a second invocation cancels the in-progress scan instead of
         // launching a concurrent one.
         if (_scanCts is not null)
         {
             await CancelScanAsync();
             return;
         }
 
         var myCts = new CancellationTokenSource();
         _scanCts = myCts;
         IsScanning = true;
         CanScan = false;
         RaiseStatus("Scanning...");
         CurrentFolderPath = path;
 
         var token = _scanCts.Token;
 
         try
         {
             var result = await Task.Run(() =>
                 _scanner.ScanFolderAsync(path, token, projectRoot, databaseOptions), token);

             if (token.IsCancellationRequested)
             {
                 throw new OperationCanceledException(token);
             }

             ScannedFiles.Clear();
             foreach (var entry in result.NewEntries)
             {
                 ScannedFiles.Add(entry);
             }

             HasFiles = result.NewEntries.Count > 0;
             RaiseStatus(HasFiles
                 ? $"Found {result.NewEntries.Count} file(s)."
                 : "Scan complete — no video files found.");
         }
         catch (OperationCanceledException)
         {
             RaiseStatus("Scan cancelled.");
         }
         catch (Exception ex)
         {
             _logger.LogError(ex, "Folder scan failed for {FolderPath}.", path);
             RaiseStatus($"Scan failed: {ex}");
         }
         finally
         {
             var previous = Interlocked.CompareExchange(ref _scanCts, null, myCts);
             if (ReferenceEquals(previous, myCts))
             {
                 previous!.Dispose();
                 IsScanning = false;
                 CanScan = true;
             }
         }
     }

    /// <summary>Loads the media entries persisted in the active project and marks unavailable paths.</summary>
    public async Task LoadProjectFilesAsync(
        DbContextOptions<ProductionContext> databaseOptions,
        string? projectRoot)
    {
        try
        {
            var entries = await _scanner.LoadFilesAsync(databaseOptions, projectRoot);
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
                () => _scanner.ScanFilesAsync(
                    filePaths, myCts.Token, projectRoot, databaseOptions, ScanMode.Add),
                myCts.Token);
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await _scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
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
                () => _scanner.ScanFilesAsync(
                    filePaths, myCts.Token, projectRoot, databaseOptions, ScanMode.Refresh),
                myCts.Token);
            if (myCts.IsCancellationRequested)
                throw new OperationCanceledException(myCts.Token);

            var entries = await _scanner.LoadFilesAsync(databaseOptions, projectRoot, myCts.Token);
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
    /// Single-button dispatch for the folder-scanning toolbar. The button's label toggles
    /// between "Scan Folder" and "Cancel Scan"; both states funnel through this one method,
    /// which decides what to do based on <see cref="CanScan"/>:
    /// <list type="bullet">
    /// <item>when a scan can start (<see cref="CanScan"/> is <see langword="true"/>), it starts a scan of <paramref name="path"/>,</item>
    /// <item>when a scan is already running (<see cref="CanScan"/> is <see langword="false"/>), it cancels the in-progress scan.</item>
    /// </list>
    /// This is a synchronous command so the bound button is never disabled by the command's
    /// <see cref="System.Windows.Input.ICommand.CanExecute"/> state — unlike
    /// <see cref="ScanFolderAsync"/>, which is an async command that reports "cannot execute"
    /// while a scan is in flight and would otherwise gray out the button.
    /// </summary>
    [RelayCommand]
    public void ToggleScan(string? path)
    {
        if (CanScan)
        {
            _ = ScanFolderAsync(path ?? string.Empty);
        }
        else
        {
            _ = CancelScanAsync();
        }
    }

    /// <summary>
    /// Gets a value indicating whether a scan is currently cancellable.
    /// </summary>
    private bool CanCancel() => _scanCts is not null;
}

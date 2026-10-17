using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    /// Gets or sets the scan status message.
    /// </summary>
    [ObservableProperty]
    private string? _scanStatus;

    /// <summary>
    /// Gets or sets any scan error message.
    /// </summary>
    [ObservableProperty]
    private string? _scanError;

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
    /// </summary>
    [RelayCommand]
    public async Task ScanFolderAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            ScanError = "Please enter a folder path.";
            return;
        }

        IsScanning = true;
        CanScan = false;
        ScanError = null;
        ScanStatus = "Scanning...";
        CurrentFolderPath = path;

        try
        {
            // Run the scan on a background thread to avoid blocking the UI.
            var entries = await Task.Run(() => _scanner.ScanFolderAsync(path));

            // Update the observable collection (this runs back on the UI thread
            // because we awaited, which marshals back to the captured SynchronizationContext).
            ScannedFiles.Clear();
            foreach (var entry in entries)
            {
                ScannedFiles.Add(entry);
            }

            HasFiles = entries.Count > 0;
            ScanStatus = HasFiles
                ? $"Found {entries.Count} file(s)."
                : "Scan complete — no video files found.";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Folder scan failed for {FolderPath}.", path);

            // Surface the full exception (message, inner exception, and stack trace) so
            // database or scanner failures are diagnosable directly from the UI.
            ScanError = $"Scan failed: {ex}";
            ScanStatus = null;
        }
        finally
        {
            IsScanning = false;
            CanScan = true;
        }
    }
}

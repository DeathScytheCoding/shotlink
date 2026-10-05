using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    /// Initializes a new instance of the <see cref="FolderBrowserViewModel"/> class.
    /// </summary>
    public FolderBrowserViewModel(IFileScannerService scanner)
    {
        _scanner = scanner;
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
            _scanError = "Please enter a folder path.";
            return;
        }

        _isScanning = true;
        _scanError = null;
        _scanStatus = "Scanning...";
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

            _scanStatus = $"Found {entries.Count} file(s).";
        }
        catch (Exception ex)
        {
            _scanError = $"Scan failed: {ex.Message}";
            _scanStatus = null;
        }
        finally
        {
            _isScanning = false;
        }
    }
}

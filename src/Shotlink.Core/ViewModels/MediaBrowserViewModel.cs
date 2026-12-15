using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Core.Services;

namespace Shotlink.Core.ViewModels;

/// <summary>One row in the media browser: a sub-folder or a supported video file (V1-32).</summary>
public sealed partial class MediaBrowserItem : ObservableObject
{
    /// <summary>Gets the display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the absolute path.</summary>
    public string FullPath { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether this row is a folder.</summary>
    public bool IsFolder { get; init; }

    /// <summary>Gets the file size in bytes (0 for folders).</summary>
    public long SizeBytes { get; init; }

    /// <summary>True when this file is already part of the open project's media.</summary>
    [ObservableProperty]
    private bool _inProject;

    /// <summary>Gets a value indicating whether this row is a video file.</summary>
    public bool IsFile => !IsFolder;
}

/// <summary>
/// Browses folders on disk, lists supported video files, previews the selected file in the shared
/// player, and adds files to the project's media (V1-32). Folder listing lives here in Core;
/// the Desktop layer only supplies a folder picker. Adding delegates to the existing scanner, which
/// matches by normalized absolute path, so a file is never added to a project twice.
/// </summary>
public sealed partial class MediaBrowserViewModel : BaseViewModel
{
    private HashSet<string> _projectPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly PathResolver _pathResolver;

    /// <summary>The active project folder used to scope media-root approvals.</summary>
    public string? ProjectRoot { get; set; }

    /// <summary>Creates a browser that respects the shared user-approved media roots.</summary>
    public MediaBrowserViewModel(PathResolver? pathResolver = null)
        => _pathResolver = pathResolver ?? new PathResolver();

    /// <summary>Gets the folders and video files in <see cref="CurrentFolder"/>.</summary>
    public ObservableCollection<MediaBrowserItem> Items { get; } = new();

    /// <summary>The folder currently listed; empty before a folder is chosen.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoUp), nameof(HasFolder))]
    private string _currentFolder = string.Empty;

    /// <summary>The selected row (folder or file).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedFile), nameof(HasSelectedFile), nameof(CanAddSelected))]
    private MediaBrowserItem? _selectedItem;

    /// <summary>True once a folder has been opened.</summary>
    public bool HasFolder => CurrentFolder.Length > 0;

    /// <summary>True when the current folder has a parent to go up to.</summary>
    public bool CanGoUp => HasFolder && Directory.GetParent(CurrentFolder) is not null;

    /// <summary>True when the selection is a video file.</summary>
    public bool HasSelectedFile => SelectedItem is { IsFile: true };

    /// <summary>True when the selected file is not yet in the project.</summary>
    public bool CanAddSelected => SelectedItem is { IsFile: true, InProject: false };

    /// <summary>
    /// A transient (never persisted) <see cref="FileEntry"/> for the selected file so the shared
    /// player can preview it without it being in the project. Null when a folder or nothing is selected.
    /// </summary>
    public FileEntry? SelectedFile => SelectedItem is { IsFile: true } item
        ? new FileEntry { FileName = item.Name, FilePath = item.FullPath, FileSize = item.SizeBytes }
        : null;

    /// <summary>Tells the browser which absolute paths are already in the project, refreshing the badges.</summary>
    public void SetProjectPaths(IEnumerable<string> absolutePaths)
    {
        _projectPaths = absolutePaths
            .Select(p => { try { return Path.GetFullPath(p); } catch { return p; } })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
            item.InProject = item.IsFile && _projectPaths.Contains(item.FullPath);
        OnPropertyChanged(nameof(CanAddSelected));
    }

    /// <summary>Lists <paramref name="folder"/>: sub-folders first, then supported video files.</summary>
    public bool NavigateTo(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            if (!_pathResolver.IsApprovedAndSafe(full, ProjectRoot))
            {
                RaiseStatus("Choose this folder with Browse before opening it.", StatusBarSeverity.Warning);
                return false;
            }
            if (!_pathResolver.FileSystem.DirectoryExists(full))
            {
                RaiseStatus($"Folder not found: {full}", StatusBarSeverity.Warning);
                return false;
            }

            var listing = new List<MediaBrowserItem>();
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            foreach (var dir in _pathResolver.FileSystem.EnumerateDirectories(full, "*", options).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                if (_pathResolver.IsApprovedAndSafe(dir, ProjectRoot))
                    listing.Add(new MediaBrowserItem { Name = Path.GetFileName(dir), FullPath = dir, IsFolder = true });

            foreach (var file in _pathResolver.FileSystem.EnumerateFiles(full, "*", options).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (!FileScannerService.SupportedVideoExtensions.Contains(Path.GetExtension(file)))
                    continue;
                if (!_pathResolver.IsApprovedAndSafe(file, ProjectRoot))
                    continue;

                long size = 0;
                try { size = _pathResolver.FileSystem.GetMetadata(file).Length; } catch { /* size is informational only */ }
                listing.Add(new MediaBrowserItem
                {
                    Name = Path.GetFileName(file),
                    FullPath = file,
                    SizeBytes = size,
                    InProject = _projectPaths.Contains(Path.GetFullPath(file)),
                });
            }

            SelectedItem = null;
            Items.Clear();
            foreach (var item in listing)
                Items.Add(item);
            CurrentFolder = full;
            return true;
        }
        catch (Exception ex)
        {
            RaiseStatus($"Could not open folder: {ex.Message}", StatusBarSeverity.Error);
            return false;
        }
    }

    /// <summary>Navigates to the parent folder, if any.</summary>
    public void GoUp()
    {
        if (Directory.GetParent(CurrentFolder) is { } parent)
            NavigateTo(parent.FullName);
    }

    /// <summary>Opens the selected folder (double-click).</summary>
    public void OpenSelectedFolder()
    {
        if (SelectedItem is { IsFolder: true } folder)
            NavigateTo(folder.FullPath);
    }
}

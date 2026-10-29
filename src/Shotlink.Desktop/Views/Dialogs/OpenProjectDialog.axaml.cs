using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Shotlink.Core.Projects;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// Modal dialog for opening an existing project. Shows the recent-project history (most-recent
/// first) and offers a Browse button to open another <c>.shotlink</c> file. Returns the chosen
/// project path, or <c>null</c> when cancelled.
/// </summary>
public partial class OpenProjectDialog : Window
{
    private readonly IRecentProjectStore? _recentStore;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public OpenProjectDialog()
    {
        InitializeComponent();
        _ = LoadRecentAsync();
    }

    public OpenProjectDialog(IRecentProjectStore recentStore) : this()
    {
        _recentStore = recentStore;
    }

    private async Task LoadRecentAsync()
    {
        if (_recentStore is null)
            return;

        var items = await _recentStore.GetAsync();
        RecentList.ItemsSource = new ObservableCollection<RecentProject>(items);
    }

    private async void OnBrowseClicked(object? sender, RoutedEventArgs e)
    {
        var path = await OpenShotlinkFileAsync();
        if (!string.IsNullOrWhiteSpace(path))
            Close(path);
    }

    private async void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Close(null);
    }

    private async void OnRecentSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (RecentList.SelectedItem is not RecentProject selected)
            return;

        Close(selected.Path);
    }

    private async Task<string?> OpenShotlinkFileAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
            return null;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open Project File",
            AllowMultiple = false,
            FileTypeFilter = new[] { ShotlinkFileFilter },
        });

        if (files is { Count: > 0 })
            return NormalizePath(files[0].Path.LocalPath);

        return null;
    }

    private static string NormalizePath(string path)
    {
        var dir = Path.GetDirectoryName(path);
        var file = Path.GetFileName(path);
        return dir is null ? file : Path.Combine(dir, file);
    }

    private static readonly FilePickerFileType ShotlinkFileFilter = new("Shotlink Project")
    {
        Patterns = new[] { "*.shotlink" },
    };
}

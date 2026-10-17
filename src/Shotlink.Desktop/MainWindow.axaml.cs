using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    // --- Folder picker (UI-specific: requires the top-level StorageProvider) ---

    private async void OnBrowseFolderClicked(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            return;
        }

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { AllowMultiple = false });

        if (folders is { Count: > 0 } && DataContext is MainWindowViewModel vm)
        {
            vm.FolderBrowser.FolderPathInput = folders[0].Path.LocalPath;
        }
    }

    // --- Add Shot dialog (UI-specific: modal window) ---

    private async void OnAddShotClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel mainVm) return;

        var dialog = new Views.Dialogs.AddShotDialog(mainVm.ShotList);
        var result = await dialog.ShowDialog<bool>(this);

        if (result == true)
        {
            mainVm.StatusBarMessage = "Shot created.";
        }
    }
}

using Avalonia;
using Avalonia.VisualTree;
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

    // --- Edit Shot dialog (UI-specific: modal window) ---

    private async void OnEditShotClicked(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel mainVm) return;

        var shot = mainVm.ShotList.SelectedShot;
        if (shot is null)
        {
            return;
        }

        var dialog = new Views.Dialogs.EditShotDialog(mainVm.ShotList, shot);
        var result = await dialog.ShowDialog<bool>(this);

        if (result == true)
        {
            mainVm.StatusBarMessage = "Shot updated.";
        }
    }

    // --- Per-clip unlink (nested DataTemplate can't resolve parent VM at compile time) ---

    private async void OnUnlinkClipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        var linkedClip = btn.DataContext as LinkedClip;
        if (linkedClip is null) return;

        // Walk up the visual tree to find the enclosing ShotItemViewModel.
        var element = btn.GetVisualParent();
        while (element is Avalonia.Controls.Control control)
        {
            if (control.DataContext is ShotItemViewModel itemVm)
            {
                await itemVm.UnlinkClipAsync(linkedClip.ClipId);
                return;
            }
            element = control.GetVisualParent();
        }
    }
}

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop;

public partial class MainWindow : Window
{
    /// <summary>
    /// Application data format carrying the FileEntry database ID (never the file path).
    /// </summary>
    private static readonly DataFormat<string> ClipIdFormat =
        DataFormat.CreateStringApplicationFormat("Shotlink.FileEntryId");

    /// <summary>
    /// Subtle highlight applied to a shot item while a valid clip is dragged over it.
    /// </summary>
    private static readonly IBrush DropHighlightBrush = new SolidColorBrush(Color.Parse("#334C8DFF"));

    public MainWindow()
    {
        InitializeComponent();
        WireFileListDrag();
        WireShotListDrop();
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

    // --- Drag & drop (UI-specific: pointer events + data transfer) ---

    private void WireFileListDrag()
    {
        FileList.ContainerPrepared += (_, args) =>
        {
            if (args.Container is Control container)
            {
                container.AddHandler(InputElement.PointerPressedEvent, OnFileItemPointerPressed, RoutingStrategies.Direct);
            }
        };
    }

    private void WireShotListDrop()
    {
        ShotList.ContainerPrepared += (_, args) =>
        {
            if (args.Container is TemplatedControl container)
            {
                DragDrop.SetAllowDrop(container, true);
                container.AddHandler(DragDrop.DropEvent, OnShotItemDrop, RoutingStrategies.Direct);
                container.AddHandler(DragDrop.DragOverEvent, OnShotItemDragOver, RoutingStrategies.Direct);
                container.AddHandler(DragDrop.DragLeaveEvent, OnShotItemDragLeave, RoutingStrategies.Direct);
            }
        };
    }

    private void OnFileItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control container) return;
        if (container.DataContext is not FileEntry fileEntry) return;

        // Only the database ID travels through the drag payload — never the file path.
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(ClipIdFormat, fileEntry.Id.ToString()));

        _ = DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Copy);
    }

    private void OnShotItemDragOver(object? sender, DragEventArgs e)
    {
        if (sender is not TemplatedControl container) return;
        if (container.DataContext is not ShotItemViewModel) return;

        if (e.DataTransfer.Contains(ClipIdFormat))
        {
            e.DragEffects = DragDropEffects.Copy;
            container.Background = DropHighlightBrush;
        }
    }

    private void OnShotItemDragLeave(object? sender, DragEventArgs e)
    {
        if (sender is TemplatedControl container)
        {
            ResetDropHighlight(container);
        }
    }

    private async void OnShotItemDrop(object? sender, DragEventArgs e)
    {
        if (sender is not TemplatedControl container) return;
        if (container.DataContext is not ShotItemViewModel shotVm) return;

        ResetDropHighlight(container);

        var clipIdString = e.DataTransfer.TryGetValue<string>(ClipIdFormat);
        if (clipIdString is null) return;

        if (!Guid.TryParse(clipIdString, out var clipId)) return;

        e.DragEffects = DragDropEffects.Copy;

        if (DataContext is not MainWindowViewModel mainVm) return;

        try
        {
            var (success, message) = await mainVm.ShotList.LinkClipToShotAsync(shotVm.ShotId, clipId);
            mainVm.StatusBarMessage = message;
        }
        catch (Exception ex)
        {
            var logger = App.Services.GetRequiredService<ILogger<MainWindow>>();
            logger.LogError(ex, "Failed to link clip {ClipId} to shot {ShotId}.", clipId, shotVm.ShotId);
            mainVm.StatusBarMessage = $"Error linking clip: {ex.Message}";
        }
    }

    private static void ResetDropHighlight(TemplatedControl container)
    {
        // Reset to the theme default so the item returns to its normal appearance.
        container.SetValue(TemplatedControl.BackgroundProperty, AvaloniaProperty.UnsetValue);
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

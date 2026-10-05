using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop;

public partial class MainWindow : Window
{
    private static readonly DataFormat<string> ClipIdFormat = DataFormat.CreateStringApplicationFormat("MyApp.ClipId");

    public MainWindow()
    {
        InitializeComponent();
        WireFileListDrag();
        WireShotListDrop();
    }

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
            if (args.Container is Control container)
            {
                DragDrop.SetAllowDrop(container, true);
                container.AddHandler(DragDrop.DropEvent, OnShotItemDrop, RoutingStrategies.Direct);
            }
        };
    }

    private void OnFileItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control container) return;
        if (container.DataContext is not FileEntry fileEntry) return;

        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(ClipIdFormat, fileEntry.Id.ToString()));

        _ = DragDrop.DoDragDropAsync(e, transfer, DragDropEffects.Copy);
    }

    private async void OnShotItemDrop(object? sender, DragEventArgs e)
    {
        if (sender is not Control container) return;
        if (container.DataContext is not ShotItemViewModel shotVm) return;

        var clipIdString = e.DataTransfer.TryGetValue<string>(ClipIdFormat);
        if (clipIdString is null) return;

        if (!Guid.TryParse(clipIdString, out var clipId)) return;

        e.DragEffects = DragDropEffects.Copy;

        if (DataContext is not MainWindowViewModel mainVm) return;

        var (success, message) = await mainVm.ShotList.LinkClipToShotAsync(shotVm.ShotId, clipId);
        mainVm.StatusBarMessage = message;
    }
}

using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Views;

/// <summary>
/// The read-only right panel of the Transfer page. Lists the clips linked to the currently selected
/// shot with per-clip metadata resolved from the <see cref="Shotlink.Core.Entities.FileEntry"/> rows.
/// Its DataContext is the <see cref="Shotlink.Core.ViewModels.TransferPaneViewModel"/> owned by the
/// <see cref="Shotlink.Core.ViewModels.MainWindowViewModel"/>.
///
/// Each clip row exposes a native file drag: dragging a present clip copies the original media file
/// to the drop target (for example File Explorer or DaVinci Resolve). A click only selects the row.
/// </summary>
public partial class TransferClipsPane : UserControl
{
    /// <summary>
    /// Minimum pointer travel, in device-independent pixels, before a press becomes a drag. A click
    /// or tiny movement below this threshold selects the row without starting a drag.
    /// </summary>
    private const int DragGestureThreshold = 5;

    private TransferClipViewModel? _dragClip;
    private PointerPressedEventArgs? _dragPressed;
    private Point _dragStart;
    private bool _dragStarted;

    public TransferClipsPane() => InitializeComponent();

    /// <summary>
    /// Stores the press so a subsequent movement may start the drag. The drag itself is deferred to
    /// <see cref="Row_PointerMoved"/> once travel exceeds <see cref="DragGestureThreshold"/>.
    /// </summary>
    private void Row_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragStart = e.GetPosition(this);
        _dragPressed = e;
        _dragClip = ResolveClip(sender);
        _dragStarted = false;
    }

    /// <summary>
    /// Once pointer travel exceeds the threshold, start the native drag using the stored press event.
    /// </summary>
    private async void Row_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStarted || _dragPressed is null)
            return;

        var position = e.GetPosition(this);
        var delta = position - _dragStart;
        if (Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y) < DragGestureThreshold)
            return;

        _dragStarted = true;
        var pressed = _dragPressed;
        _dragPressed = null;

        await StartDragAsync(_dragClip, pressed);
    }

    /// <summary>
    /// Clear gesture state on release so a click/tiny movement never lingers as an in-progress drag.
    /// </summary>
    private void Row_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragPressed = null;
        _dragClip = null;
        _dragStarted = false;
    }

    private static TransferClipViewModel? ResolveClip(object? sender)
    {
        if (sender is not Control control)
            return null;

        // The DataTemplate's Border DataContext is the clip's view model.
        return control.DataContext as TransferClipViewModel;
    }

    /// <summary>
    /// Packages the clip's original media file as a native Copy drag. Returns immediately when the
    /// clip is missing, its file no longer exists, or the window has no storage provider.
    /// </summary>
    private async Task StartDragAsync(TransferClipViewModel? clip, PointerPressedEventArgs pressed)
    {
        if (clip is null || clip.IsMissing || !clip.IsSafeForMediaAccess)
            return;

        if (!File.Exists(clip.ResolvedFilePath))
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        var storageProvider = topLevel?.StorageProvider;
        if (storageProvider is null)
            return;

        var storageFile = await storageProvider.TryGetFileFromPathAsync(clip.ResolvedFilePath);
        if (storageFile is null)
            return;

        var data = new DataTransfer();
        data.Add(DataTransferItem.CreateFile(storageFile));

        // Copy is the only advertised effect; Move and Link are intentionally omitted.
        try
        {
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy);
        }
        catch
        {
            // A routine drag failure (for example the storage provider rejecting the file) must not
            // crash the UI, and no modal dialog is shown for it; the row stays available to retry.
        }
        finally
        {
            _dragStarted = false;
            _dragPressed = null;
            _dragClip = null;
        }
    }
}

using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Views;

/// <summary>
/// The single shared shot-list panel used by both the Shot and Transfer pages. Its DataContext is
/// the <see cref="ShotListViewModel"/> owned by the <see cref="MainWindowViewModel"/>, so the shot
/// list selection and items are shared across pages (one live pane, never a copy).
/// </summary>
public partial class ShotListPane : UserControl
{
    /// <inheritdoc/>
    public ShotListPane()
    {
        InitializeComponent();
    }

    // --- Per-clip unlink (nested DataTemplate can't resolve parent VM at compile time) ---

    // Mirrors the Link page's handler: the button's DataContext is a <see cref="LinkedClip"/> and
    // the enclosing ShotItemViewModel is found by walking the visual tree up from the button.
    private async void OnUnlinkClipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;

        var linkedClip = btn.DataContext as LinkedClip;
        if (linkedClip is null) return;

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

    // V1-07: reveal the clip's file in Explorer. The resolution and missing-file reporting live in
    // ShotListViewModel.OpenClipFolderAsync; this only supplies the clip id.
    private void OnOpenClipFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LinkedClip clip } && DataContext is ShotListViewModel list)
            _ = list.OpenClipFolderAsync(clip.ClipId);
    }

    private void OnUnlinkPointerEntered(object? sender, RoutedEventArgs e)
    {
        var brush = FindUnlinkMark(sender as Button);
        if (brush is not null)
            brush.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.Parse("#D8B4FE")));
    }

    private void OnUnlinkPointerExited(object? sender, RoutedEventArgs e)
    {
        var brush = FindUnlinkMark(sender as Button);
        if (brush is not null)
            brush.SetValue(Shape.StrokeProperty, new SolidColorBrush(Colors.White));
    }

    private static Path? FindUnlinkMark(Button? button)
    {
        return button?.Content as Path;
    }
}

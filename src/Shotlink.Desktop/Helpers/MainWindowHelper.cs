using Avalonia.Controls;
using Avalonia.VisualTree;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Helpers;

/// <summary>
/// Finds the owning <see cref="MainWindow"/> and returns an action that sets its transient
/// status-bar message. Used by Desktop-only panes (e.g. <see cref="ShotEditorPane"/>) to report
/// success without introducing a Core dependency.
/// </summary>
public static class MainWindowHelper
{
    /// <summary>
    /// Walks up the visual tree from the given start element to locate the owning
    /// <see cref="MainWindow"/>, exposing an action that sets its transient status message.
    /// </summary>
    /// <param name="start">The element to begin walking from (typically the pane itself).</param>
    /// <param name="setter">The action that sets the status message, or null when the owner was not found.</param>
    /// <returns>True when a <see cref="MainWindow"/> was found; otherwise false.</returns>
    public static bool StatusSender(Control start, out System.Action<string?> setter)
    {
        setter = null!;
        var element = start.GetVisualParent();
        while (element is Control control)
        {
            if (control is MainWindow win)
            {
                setter = win.DataContext is MainWindowViewModel vm
                    ? (System.Action<string?>)(msg => vm.ShowTransientStatus(msg ?? string.Empty))
                    : null!;
                return setter is not null;
            }
            element = control.GetVisualParent();
        }
        return false;
    }
}

using System.Threading.Tasks;
using Avalonia.Controls;

namespace Shotlink.Desktop;

/// <summary>
/// Desktop-side entry point for the Project menu dialogs. The Core project view model
/// (<see cref="Shotlink.Core.ViewModels.ProjectBarViewModel"/>) owns all command logic and user
/// reporting; it only needs this service to surface the right dialog and return the user's
/// choice. Registered as a singleton in the Desktop layer.
/// </summary>
public interface IDesktopProjectDialogService
{
    /// <summary>
    /// Gets the pending New Project dialog window, or <c>null</c> when none is open.
    /// </summary>
    Window? Dialog { get; }

    /// <summary>
    /// Gets the pending Save-As dialog window, or <c>null</c> when none is open.
    /// </summary>
    Window? SaveAsDialog { get; }

    /// <summary>
    /// Opens the New Project dialog and returns the absolute <c>.shotlink</c> destination, or
    /// <c>null</c> when the user cancels.
    /// </summary>
    /// <param name="owner">The window that owns the dialog.</param>
    Task<string?> ShowNewProjectDialogAsync(Window owner);

    /// <summary>
    /// Opens the Open Project dialog and returns the chosen project path, or <c>null</c> when the
    /// user cancels.
    /// </summary>
    /// <param name="owner">The window that owns the dialog.</param>
    Task<string?> ShowOpenProjectDialogAsync(Window owner);

    /// <summary>
    /// Opens the Save-As dialog and returns the destination path, or <c>null</c> when the user
    /// cancels.
    /// </summary>
    /// <param name="owner">The window that owns the dialog.</param>
    Task<string?> ShowSaveAsDialogAsync(Window owner);
}

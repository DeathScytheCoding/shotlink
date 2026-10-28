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

    /// <summary>
    /// Shows a persistent single-button modal that surfaces an operational failure the user must
    /// acknowledge (for example, a project whose file has been moved or deleted). Unlike the
    /// transient status bar, it does not auto-clear.
    /// </summary>
    /// <param name="message">The user-facing message to display.</param>
    Task ShowProjectNotFoundDialogAsync(string message);

    /// <summary>
    /// Shows a persistent single-button modal that surfaces the duplicate-project-name failure from
    /// File > New Project. Unlike the transient status bar, it does not auto-clear, so the
    /// "A project with that name already exists at the chosen location." message stays visible.
    /// </summary>
    /// <param name="message">The user-facing message to display.</param>
    Task ShowDuplicateProjectNameDialogAsync(string message);
}

using System;

namespace Shotlink.Desktop.Views.Dialogs;

/// <summary>
/// The action selected by the user in the <see cref="LauncherModal"/>. Returned to the caller via
/// <see cref="Window.ShowDialog{T}(Window)"/> so the app can decide how to open the chosen project.
/// </summary>
public sealed class LauncherResult
{
    /// <summary>
    /// The kind of action the launcher selected.
    /// </summary>
    public enum LauncherAction
    {
        /// <summary>
        /// No selection was made; the app should not open a project.
        /// </summary>
        Cancel = 0,

        /// <summary>
        /// Create a new project at the destination path. The path points to a <c>.shotlink</c> file
        /// that does not yet exist.
        /// </summary>
        Create,

        /// <summary>
        /// Open an existing project at the given <c>.shotlink</c> path.
        /// </summary>
        Open,
    }

    /// <summary>
    /// Gets the action the user selected.
    /// </summary>
    public LauncherAction Action { get; }

    /// <summary>
    /// Gets the associated <c>.shotlink</c> path, or <c>null</c> for <see cref="LauncherAction.Cancel"/>.
    /// </summary>
    public string? Path { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="LauncherResult"/> class.
    /// </summary>
    /// <param name="action">The action the user selected.</param>
    /// <param name="path">The project path, or <c>null</c> when cancelled.</param>
    public LauncherResult(LauncherAction action, string? path)
    {
        Action = action;
        Path = path;
    }

    /// <summary>
    /// Creates a cancel result (no action).
    /// </summary>
    public static LauncherResult Cancel() => new(LauncherAction.Cancel, null);

    /// <summary>
    /// Creates a create result pointing at a not-yet-existing <c>.shotlink</c> destination.
    /// </summary>
    public static LauncherResult Create(string path) => new(LauncherAction.Create, path);

    /// <summary>
    /// Creates an open result pointing at an existing <c>.shotlink</c> file.
    /// </summary>
    public static LauncherResult Open(string path) => new(LauncherAction.Open, path);
}

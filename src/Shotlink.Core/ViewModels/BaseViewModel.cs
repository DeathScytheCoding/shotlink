using CommunityToolkit.Mvvm.ComponentModel;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Base class for ViewModels that provides MVVM functionality.
/// Children can funnel status messages through the consolidated bottom-center status bar
/// via <see cref="StatusChanged"/> and <see cref="RaiseStatus"/> instead of maintaining
/// their own per-pane display properties.
/// </summary>
public abstract class BaseViewModel : ObservableObject
{
    /// <summary>
    /// Raised when a child view model has a status message to show in the consolidated
    /// bottom-center status bar. The window's view model subscribes and routes these through
    /// its own transient status host, which the Desktop layer auto-clears after 10 seconds
    /// of inactivity.
    /// </summary>
    public event Action<string>? StatusChanged;

    /// <summary>
    /// Raises the <see cref="StatusChanged"/> event with the given message.
    /// No-ops when no subscribers are attached, so it is safe to call unconditionally.
    /// </summary>
    protected void RaiseStatus(string message) => StatusChanged?.Invoke(message);
}

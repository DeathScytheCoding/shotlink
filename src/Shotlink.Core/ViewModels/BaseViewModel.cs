using CommunityToolkit.Mvvm.ComponentModel;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Base class for ViewModels that provides MVVM functionality.
/// children can funnel status messages through the consolidated bottom-center status bar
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
    /// Raised alongside <see cref="StatusChanged"/> to indicate the severity of the next
    /// message. The window's view model subscribes and routes these through its transient
    /// status host. Warnings and errors are held on screen longer than normal messages so the
    /// user has time to read them. When raised without a matching <see cref="StatusChanged"/>
    /// event, the severity applies to whatever message is currently displayed.
    /// </summary>
    public event Action<StatusBarSeverity>? StatusSeverityChanged;

    /// <summary>
    /// Raises the <see cref="StatusChanged"/> event with the given message.
    /// No-ops when no subscribers are attached, so it is safe to call unconditionally.
    /// </summary>
    protected void RaiseStatus(string message) => StatusChanged?.Invoke(message);

    /// <summary>
    /// Raises the <see cref="StatusChanged"/> message and, in the same call, the matching
    /// <see cref="StatusSeverityChanged"/> so the message and its severity reach the consolidated
    /// status bar together. No-ops when no subscribers are attached, so it is safe to call
    /// unconditionally.
    /// </summary>
    protected void RaiseStatus(string message, StatusBarSeverity severity)
    {
        StatusChanged?.Invoke(message);
        StatusSeverityChanged?.Invoke(severity);
    }

    /// <summary>
    /// Raises the <see cref="StatusSeverityChanged"/> event with the given severity.
    /// No-ops when no subscribers are attached, so it is safe to call unconditionally.
    /// </summary>
    protected void RaiseStatusSeverity(StatusBarSeverity severity)
        => StatusSeverityChanged?.Invoke(severity);
}

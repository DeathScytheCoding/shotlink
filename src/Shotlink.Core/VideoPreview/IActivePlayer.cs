using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;

namespace Shotlink.Core.VideoPreview;

/// <summary>
/// UI-agnostic glue between <see cref="ViewModels.MainWindowViewModel"/> (Core) and the Desktop
/// video player. The Link page publishes its selected clip and active page onto this interface so
/// the Desktop layer can drive playback without Core knowing anything about LibVLCSharp or Avalonia.
///
/// This interface is intentionally free of any UI-framework types. <see cref="ViewModels.MainWindowViewModel"/>
/// implements it and is the single <see cref="IActivePlayer"/> the Desktop coordinator observes.
/// </summary>
public interface IActivePlayer
{
    /// <summary>
    /// The active application page. Desktop uses this to stop and clear playback when the user is on
    /// the Shot or Transfer page (FR-6, FR-7).
    /// </summary>
    object ActivePage { get; }

    /// <summary>
    /// Gets or sets a value indicating whether the standalone video player window is currently open.
    /// Reflects the single source of truth (<see cref="ViewModels.MainWindowViewModel.IsPlayerOpen"/>)
    /// so the Desktop coordinator can toggle the window without Core knowing about the Desktop layer.
    /// </summary>
    bool IsPlayerOpen { get; set; }

    /// <summary>
    /// Raised when the selected clip on the Link page changes. The payload is the selected
    /// <see cref="FileEntry"/> (nullable) plus the active project root so the Desktop layer can
    /// resolve the media path. Raised by <see cref="ViewModels.MainWindowViewModel"/> whenever the
    /// link panel selection changes.
    /// </summary>
    event SelectedClipChangedHandler? SelectedClipChanged;

    /// <summary>
    /// Raised when the active application page changes (Shot/Link/Transfer). The Desktop layer uses
    /// this to stop and clear playback when the user leaves the Link page (FR-6, FR-7) and to resume
    /// playback when they return (FR-8).
    /// </summary>
    event Action<AppPage>? PageChanged;
}

/// <summary>Delegate raised when the selected Link clip changes.</summary>
public delegate void SelectedClipChangedHandler(FileEntry? selectedFile, string? projectRoot);

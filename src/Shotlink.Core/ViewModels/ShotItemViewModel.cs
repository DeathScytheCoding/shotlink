using CommunityToolkit.Mvvm.ComponentModel;
using Shotlink.Core.Entities;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model representing a single Shot in the shot list panel.
/// Exposes display properties and clip count for binding.
/// </summary>
public partial class ShotItemViewModel : BaseViewModel
{
    /// <summary>
    /// Gets the immutable database identity of the shot.
    /// </summary>
    public Guid ShotId { get; }

    /// <summary>
    /// Gets or sets the display name of the shot.
    /// </summary>
    [ObservableProperty]
    private string _name;

    /// <summary>
    /// Gets or sets the status of the shot.
    /// </summary>
    [ObservableProperty]
    private ShotStatus _status;

    /// <summary>
    /// Gets a value indicating whether any status text should be displayed for this shot.
    /// The clip count is shown in all cases; only the status word varies. A shot whose
    /// first clip has been linked (see <see cref="ShotStatus.Linked"/>) shows no status text,
    /// since the visible clip count conveys the state on its own.
    /// </summary>
    public bool ShowStatus => Status != ShotStatus.Linked;

    /// <summary>
    /// Gets or sets optional notes about this shot.
    /// </summary>
    [ObservableProperty]
    private string? _notes;

    /// <summary>
    /// Gets a value indicating whether any non-blank notes text should be displayed for this shot.
    /// </summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>
    /// Gets or sets the number of clips linked to this shot.
    /// </summary>
    [ObservableProperty]
    private int _clipCount;

    /// <summary>
    /// Gets or sets a message shown after a link operation (e.g. "already linked").
    /// </summary>
    [ObservableProperty]
    private string? _lastLinkMessage;

    /// <summary>
    /// Raises property-change notifications for the derived flags that depend on Notes.
    /// Called by the source-generated setter for <see cref="Notes"/>.
    /// </summary>
    partial void OnNotesChanged(string? value) => OnPropertyChanged(nameof(HasNotes));

    /// <summary>
    /// Raises property-change notifications for the derived flags that depend on Status.
    /// Called by the source-generated setter for <see cref="Status"/>.
    /// </summary>
    partial void OnStatusChanged(ShotStatus value) => OnPropertyChanged(nameof(ShowStatus));

    /// <summary>
    /// Initializes a new instance from a <see cref="Shot"/> entity.
    /// </summary>
    public ShotItemViewModel(Shot shot)
    {
        ShotId = shot.Id;
        _name = shot.Name;
        _status = shot.Status;
        _clipCount = shot.Clips?.Count ?? 0;
        _notes = shot.Notes;
    }
}

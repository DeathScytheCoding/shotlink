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
    /// Initializes a new instance from a <see cref="Shot"/> entity.
    /// </summary>
    public ShotItemViewModel(Shot shot)
    {
        ShotId = shot.Id;
        _name = shot.Name;
        _status = shot.Status;
        _clipCount = shot.Clips?.Count ?? 0;
    }
}

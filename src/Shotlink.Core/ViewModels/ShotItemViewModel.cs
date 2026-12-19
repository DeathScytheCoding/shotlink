using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Shotlink.Core.Entities;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// View model representing a single Shot in the shot list panel.
/// Exposes display properties, the minimum-clip threshold, the linked clips, and an
/// unlink command. Status is always derived by <see cref="ShotStatusCalculator"/> on the
/// parent <see cref="ShotListViewModel"/>; this view model only reflects it for binding.
/// </summary>
public partial class ShotItemViewModel : BaseViewModel, IDisposable
{
    private readonly ShotListViewModel? _parent;
    private bool _disposed;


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
    /// Gets or sets the status of the shot, derived via <see cref="ShotStatusCalculator"/>.
    /// Bound to the status badge in the UI.
    /// </summary>
    [ObservableProperty]
    private ShotStatus _status;

    /// <summary>
    /// Gets or sets the optional minimum number of clips this shot should contain.
    /// Null means no minimum (any clip count is "Complete" once at least one clip exists).
    /// </summary>
    [ObservableProperty]
    private int? _minimumClipsWanted;

    /// <summary>
    /// Gets a value indicating whether the shot has an explicit minimum clip threshold.
    /// Used to show the "min N" hint next to the badge.
    /// </summary>
    public bool HasMinimum => MinimumClipsWanted is not null;

    /// <summary>
    /// Gets or sets optional notes about this shot.
    /// </summary>
    [ObservableProperty]
    private string? _notes;

    /// <summary>
    /// Gets a value indicating whether any non-blank notes text should be displayed for this shot.
    /// </summary>
    /// <summary>
    /// File names of linked clips that match the current search query (V1-02), comma-separated, or
    /// null when there is no query or no clip matches. Shown on the row so the matching clip is identifiable.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMatchedClips))]
    private string? _matchedClipNames;

    /// <summary>True when <see cref="MatchedClipNames"/> has content.</summary>
    public bool HasMatchedClips => !string.IsNullOrEmpty(MatchedClipNames);

    /// <summary>True when any linked clip's media file is missing on disk (V1-04).</summary>
    public bool HasMissingMedia => LinkedClips.Any(c => c.IsActuallyMissing);

    /// <summary>True when linked media exists at an unapproved location requiring user consent.</summary>
    public bool HasBlockedMedia => LinkedClips.Any(c => c.IsAccessBlocked);

    /// <summary>True when linked media has multiple approved candidates and needs a user choice.</summary>
    public bool HasAmbiguousMedia => LinkedClips.Any(c => c.IsAmbiguous);

    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>
    /// Gets or sets the number of clips linked to this shot.
    /// </summary>
    [ObservableProperty]
    private int _clipCount;

    /// <summary>
    /// Gets the collection of clips linked to this shot, with file names resolved for display.
    /// Mutated in place by the parent on link/unlink operations.
    /// </summary>
    public ObservableCollection<LinkedClip> LinkedClips { get; } = new();

    /// <summary>
    /// Whether the linked clips should be shown for this row. Bound to the clip <see cref="LinkedClips"/>
    /// <c>ItemsControl</c> here (this is its DataContext). Delegates to the parent shot list view model
    /// so the transfer and shot pages can hide the sub-items while the link page keeps them.
    /// </summary>
    public bool ShowLinkedClips => _parent is not null && _parent.ShowLinkedClips;

    /// <summary>
    /// Raises property-change notifications for the derived flags that depend on Notes.
    /// Called by the source-generated setter for <see cref="Notes"/>.
    /// </summary>
    partial void OnNotesChanged(string? value) => OnPropertyChanged(nameof(HasNotes));

    /// <summary>
    /// Raises property-change notifications for the derived flag that depends on MinimumClipsWanted.
    /// Called by the source-generated setter for <see cref="MinimumClipsWanted"/>.
    /// </summary>
    partial void OnMinimumClipsWantedChanged(int? value) => OnPropertyChanged(nameof(HasMinimum));

    /// <summary>
    /// Initializes a new instance from a <see cref="Shot"/> entity, the list of linked clips,
    /// and a back-reference to the owning <see cref="ShotListViewModel"/> (the sole DB owner).
    /// </summary>
    public ShotItemViewModel(Shot shot, IEnumerable<LinkedClip> linkedClips, ShotListViewModel parent)
    {
        _parent = parent;
        ShotId = shot.Id;
        _name = shot.Name;
        _status = shot.Status;
        _minimumClipsWanted = shot.MinimumClipsWanted;
        _clipCount = shot.Clips?.Count ?? 0;
        _notes = shot.Notes;

        LinkedClips.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasMissingMedia));
            OnPropertyChanged(nameof(HasBlockedMedia));
            OnPropertyChanged(nameof(HasAmbiguousMedia));
        };
        foreach (var clip in linkedClips)
            LinkedClips.Add(clip);

        // Re-notify ShowLinkedClips when the parent toggles it (page switch), so the clip
        // ItemsControl's IsVisible binding updates without a reload. Guarded since the
        // constructor accepts the sole DB owner, which tests may pass as null.
        if (_parent is not null)
            _parent.PropertyChanged += OnParentPropertyChanged;
    }

    private void OnParentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShotListViewModel.ShowLinkedClips))
            OnPropertyChanged(nameof(ShowLinkedClips));
    }

    /// <summary>
    /// Removes the parent event subscription so a discarded row cannot be retained by the
    /// parent's <see cref="INotifyPropertyChanged.PropertyChanged"/> event. The parent owns the
    /// lifecycle of the rows it creates, so it should own their disposal.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        if (_parent is not null)
            _parent.PropertyChanged -= OnParentPropertyChanged;

        _disposed = true;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Gets or sets whether this shot can move up (false for the first visible shot). Maintained by
    /// the parent <see cref="ShotListViewModel"/>; bound to the up arrow's IsEnabled.
    /// </summary>
    [ObservableProperty]
    private bool _canMoveUp;

    /// <summary>
    /// Gets or sets whether this shot can move down (false for the last visible shot). Maintained by
    /// the parent <see cref="ShotListViewModel"/>; bound to the down arrow's IsEnabled.
    /// </summary>
    [ObservableProperty]
    private bool _canMoveDown;

    /// <summary>
    /// Moves this shot one position up. Delegates to the parent, which persists the new order.
    /// </summary>
    [RelayCommand]
    public async Task MoveUpAsync()
    {
        if (_parent is not null)
            await _parent.MoveShotAsync(ShotId, -1);
    }

    /// <summary>
    /// Moves this shot one position down. Delegates to the parent, which persists the new order.
    /// </summary>
    [RelayCommand]
    public async Task MoveDownAsync()
    {
        if (_parent is not null)
            await _parent.MoveShotAsync(ShotId, 1);
    }

    /// <summary>
    /// Unlinks the specified clip from this shot. Delegates to the parent, which owns all
    /// database access and recomputes/persists status via <see cref="ShotStatusCalculator"/>.
    /// </summary>
    [RelayCommand]
    public async Task UnlinkClipAsync(Guid clipId) => await _parent!.UnlinkClipFromShotAsync(ShotId, clipId);
}

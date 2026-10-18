namespace Shotlink.Core.Entities;

/// <summary>
/// Represents the current status of a shot in the production pipeline.
/// </summary>
public enum ShotStatus
{
    /// <summary>
    /// Newly added shot with no clip attached yet.
    /// </summary>
    Missing,

    /// <summary>
    /// Shot has not yet been worked on.
    /// </summary>
    Pending,

    /// <summary>
    /// Work is currently in progress on this shot.
    /// </summary>
    InProgress,

    /// <summary>
    /// Shot is complete.
    /// </summary>
    Complete,

    /// <summary>
    /// At least one clip has been linked to this shot.
    /// This status replaces Missing once the first clip is attached; it carries no
    /// UI-visible status text (the clip count is shown instead). Appended last so that
    /// existing databases—where ShotStatus is stored as an integer—are unaffected.
    /// </summary>
    Linked
}

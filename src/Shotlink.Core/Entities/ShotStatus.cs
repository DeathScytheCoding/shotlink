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
    Complete
}

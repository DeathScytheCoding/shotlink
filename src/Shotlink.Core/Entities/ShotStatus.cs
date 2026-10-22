namespace Shotlink.Core.Entities;

/// <summary>
/// Represents the current status of a shot in the production pipeline.
/// Derived automatically from clip count and minimum clips wanted via
/// <see cref="ShotStatusCalculator"/> — never set manually except during seeding.
/// </summary>
public enum ShotStatus
{
    /// <summary>
    /// No clips have been linked to this shot yet.
    /// </summary>
    Missing = 0,

    /// <summary>
    /// A minimum clip count is set and fewer than that many clips are currently linked.
    /// </summary>
    Incomplete = 1,

    /// <summary>
    /// Shot is complete: either no minimum is set (with at least one clip) or the
    /// minimum has been met or exceeded.
    /// </summary>
    Complete = 2
}

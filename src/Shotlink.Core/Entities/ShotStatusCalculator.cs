namespace Shotlink.Core.Entities;

/// <summary>
/// Single source of truth for deriving shot status from clip count and minimum.
/// Every status transition funnels through this method to guarantee consistency.
/// </summary>
public static class ShotStatusCalculator
{
    /// <summary>
    /// Derives the shot status given the current clip count and optional minimum.
    /// Rules:
    ///   0 clips → Missing (always)
    ///   No minimum set, ≥1 clip → Complete
    ///   Minimum set, 1 ≤ clips < min → Incomplete
    ///   Minimum set, clips ≥ min → Complete
    /// </summary>
    public static ShotStatus Calculate(int clipCount, int? minimumClipsWanted)
    {
        if (clipCount <= 0)
            return ShotStatus.Missing;

        if (minimumClipsWanted is null)
            return ShotStatus.Complete;

        return clipCount >= minimumClipsWanted.Value ? ShotStatus.Complete : ShotStatus.Incomplete;
    }
}

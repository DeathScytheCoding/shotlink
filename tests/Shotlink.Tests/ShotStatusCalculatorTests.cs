using Shotlink.Core.Entities;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Unit tests for the single source of truth that derives shot status from clip count and minimum.
/// </summary>
public class ShotStatusCalculatorTests
{
    [Fact]
    public void Calculate_ReturnsMissing_WhenClipCountIsZero()
    {
        // 0 clips is always Missing, regardless of whether a minimum is set.
        Assert.Equal(ShotStatus.Missing, ShotStatusCalculator.Calculate(0, null));
        Assert.Equal(ShotStatus.Missing, ShotStatusCalculator.Calculate(0, 1));
        Assert.Equal(ShotStatus.Missing, ShotStatusCalculator.Calculate(0, 5));
    }

    [Fact]
    public void Calculate_ReturnsMissing_WhenClipCountIsNegative()
    {
        // Defensive: a negative count must not be treated as "complete".
        Assert.Equal(ShotStatus.Missing, ShotStatusCalculator.Calculate(-1, null));
        Assert.Equal(ShotStatus.Missing, ShotStatusCalculator.Calculate(-3, 2));
    }

    [Fact]
    public void Calculate_ReturnsComplete_WhenNoMinimumIsSetAndAtLeastOneClipExists()
    {
        // No minimum: any non-zero clip count is complete.
        Assert.Equal(ShotStatus.Complete, ShotStatusCalculator.Calculate(1, null));
        Assert.Equal(ShotStatus.Complete, ShotStatusCalculator.Calculate(7, null));
    }

    [Fact]
    public void Calculate_ReturnsIncomplete_WhenMinimumIsSetAndNotYetMet()
    {
        // 1 <= clips < min -> Incomplete.
        Assert.Equal(ShotStatus.Incomplete, ShotStatusCalculator.Calculate(1, 3));
        Assert.Equal(ShotStatus.Incomplete, ShotStatusCalculator.Calculate(2, 5));
    }

    [Fact]
    public void Calculate_ReturnsComplete_WhenMinimumIsSetAndMetOrExceeded()
    {
        // clips >= min -> Complete.
        Assert.Equal(ShotStatus.Complete, ShotStatusCalculator.Calculate(3, 3));
        Assert.Equal(ShotStatus.Complete, ShotStatusCalculator.Calculate(5, 3));
    }

    [Fact]
    public void Calculate_ReturnsComplete_WhenMinimumIsZeroAndClipsExist()
    {
        // min == 0 is a valid "no real minimum": any clip satisfies it.
        Assert.Equal(ShotStatus.Complete, ShotStatusCalculator.Calculate(1, 0));
    }

    [Theory]
    [InlineData(0, null, ShotStatus.Missing)]
    [InlineData(0, 3, ShotStatus.Missing)]
    [InlineData(1, null, ShotStatus.Complete)]
    [InlineData(2, 5, ShotStatus.Incomplete)]
    [InlineData(3, 3, ShotStatus.Complete)]
    [InlineData(4, 2, ShotStatus.Complete)]
    public void Calculate_MatchesRules(int clipCount, int? minimumClipsWanted, ShotStatus expected)
    {
        Assert.Equal(expected, ShotStatusCalculator.Calculate(clipCount, minimumClipsWanted));
    }
}

using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TrimSelectionMathTests
{
    [Fact]
    public void Normalize_ClampsAndOrdersRange()
    {
        (double start, double end) = TrimSelectionMath.Normalize(14d, -2d, 10d);

        Assert.Equal(0d, start);
        Assert.Equal(10d, end);
    }

    [Fact]
    public void ClampHandles_PreserveMinimumSelection()
    {
        double start = TrimSelectionMath.ClampStart(9d, 5d, 10d);
        double end = TrimSelectionMath.ClampEnd(2d, 5d, 10d);

        Assert.Equal(4.9d, start, precision: 8);
        Assert.Equal(5.1d, end, precision: 8);
    }

    [Theory]
    [InlineData(double.NaN, 0d)]
    [InlineData(double.PositiveInfinity, 0d)]
    [InlineData(-5d, 0d)]
    [InlineData(15d, 10d)]
    public void ClampPosition_HandlesInvalidAndOutOfRangeValues(double value, double expected)
    {
        Assert.Equal(expected, TrimSelectionMath.ClampPosition(value, 10d));
    }

    [Theory]
    [InlineData(4d, 8d, 4d, 8d)]
    [InlineData(8d, 6d, 8d, 10d)]
    [InlineData(6d, 6d, 6d, 10d)]
    [InlineData(5.95d, 6d, 5.95d, 10d)]
    public void SetStart_BeyondEnd_OpensSelectionUntilVideoEnd(
        double position,
        double end,
        double expectedStart,
        double expectedEnd)
    {
        Assert.Equal((expectedStart, expectedEnd), TrimSelectionMath.SetStart(position, end, 10d));
    }

    [Theory]
    [InlineData(8d, 4d, 4d, 8d)]
    [InlineData(2d, 6d, 0d, 2d)]
    public void SetEnd_BeforeStart_OpensSelectionFromVideoStart(
        double position,
        double start,
        double expectedStart,
        double expectedEnd)
    {
        Assert.Equal((expectedStart, expectedEnd), TrimSelectionMath.SetEnd(position, start, 10d));
    }

    [Theory]
    [InlineData(2d, 2d, 6d)]
    [InlineData(-3d, 0d, 4d)]
    [InlineData(9d, 6d, 10d)]
    public void Move_KeepsLengthInsideFile(double start, double expectedStart, double expectedEnd)
    {
        Assert.Equal((expectedStart, expectedEnd), TrimSelectionMath.Move(start, 4d, 10d));
    }

    [Theory]
    [InlineData(1.01d, 60d, 61d / 60d)]
    [InlineData(1.01d, 0d, 1.01d)]
    [InlineData(99d, 60d, 10d)]
    public void SnapToFrame_FollowsFrameRate(double seconds, double framesPerSecond, double expected)
    {
        Assert.Equal(expected, TrimSelectionMath.SnapToFrame(seconds, framesPerSecond, 10d), precision: 9);
    }

    [Theory]
    [InlineData(7d, 3d)]
    [InlineData(6.98d, 3d)]
    [InlineData(10d, 3d)]
    [InlineData(5d, 5d)]
    [InlineData(1d, 1d)]
    [InlineData(8d, 8d)]
    public void ResolvePlaybackStart_RestartsOnlyAtTheEnd(double position, double expected)
    {
        Assert.Equal(expected, TrimSelectionMath.ResolvePlaybackStart(position, 3d, 7d, 10d));
    }
}

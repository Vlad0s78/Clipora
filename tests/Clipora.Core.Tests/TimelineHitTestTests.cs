using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TimelineHitTestTests
{
    private const double StartX = 100d;
    private const double EndX = 500d;

    [Theory]
    [InlineData(StartX - 19d, TimelineTarget.Start)]
    [InlineData(StartX - 6d, TimelineTarget.Start)]
    [InlineData(StartX + 3d, TimelineTarget.Start)]
    [InlineData(EndX - 3d, TimelineTarget.End)]
    [InlineData(EndX + 6d, TimelineTarget.End)]
    [InlineData(EndX + 19d, TimelineTarget.End)]
    [InlineData(StartX - 21d, TimelineTarget.Playhead)]
    [InlineData(StartX + 5d, TimelineTarget.Playhead)]
    [InlineData(300d, TimelineTarget.Playhead)]
    [InlineData(EndX + 21d, TimelineTarget.Playhead)]
    public void Strip_FollowsHandleZones(double pointerX, TimelineTarget expected)
    {
        Assert.Equal(expected, TimelineHitTest.ResolveStrip(pointerX, StartX, EndX));
    }

    // Фрагмент 40 с в файле на 2 ч 15 мин занимает на общем плане около 5 пикселей.
    [Fact]
    public void TinyFragment_KeepsBothHandlesReachable()
    {
        Assert.Equal(TimelineTarget.Start, TimelineHitTest.ResolveStrip(100d - 6d, 100d, 105d));
        Assert.Equal(TimelineTarget.Start, TimelineHitTest.ResolveStrip(102d, 100d, 105d));
        Assert.Equal(TimelineTarget.End, TimelineHitTest.ResolveStrip(103d, 100d, 105d));
        Assert.Equal(TimelineTarget.End, TimelineHitTest.ResolveStrip(105d + 6d, 100d, 105d));
    }

    [Theory]
    [InlineData(-11d, -11d)]
    [InlineData(-6d, -6d)]
    [InlineData(0d, 0d)]
    [InlineData(6d, 6d)]
    [InlineData(11d, 11d)]
    [InlineData(14d, 14d)]
    [InlineData(15d, 0d)]
    [InlineData(-200d, 0d)]
    public void PlayheadOffset_IsKeptOnlyNearTheFlag(double distance, double expected)
    {
        Assert.Equal(expected, TimelineHitTest.GetPlayheadOffset(StartX + distance, StartX));
    }
}

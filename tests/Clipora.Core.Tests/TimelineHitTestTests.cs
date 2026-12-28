using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TimelineHitTestTests
{
    private const double StartX = 100d;
    private const double EndX = 500d;

    [Theory]
    [InlineData(StartX)]
    [InlineData(EndX)]
    [InlineData(StartX - 10d)]
    [InlineData(EndX + 10d)]
    [InlineData(300d)]
    public void Ruler_AlwaysBelongsToPlayhead(double pointerX)
    {
        Assert.Equal(
            TimelineTarget.Playhead,
            TimelineHitTest.Resolve(pointerX, isOverRuler: true, StartX, EndX, playheadX: 300d));
    }

    [Theory]
    [InlineData(StartX, StartX)]
    [InlineData(StartX + 6d, StartX)]
    [InlineData(EndX, EndX)]
    [InlineData(EndX - 6d, EndX)]
    public void PlayheadStandingOnEdge_CanBeGrabbedFromInside(double pointerX, double playheadX)
    {
        Assert.Equal(
            TimelineTarget.Playhead,
            TimelineHitTest.Resolve(pointerX, isOverRuler: false, StartX, EndX, playheadX));
    }

    [Theory]
    [InlineData(StartX - 1d, TimelineTarget.Start)]
    [InlineData(StartX - 24d, TimelineTarget.Start)]
    [InlineData(EndX + 1d, TimelineTarget.End)]
    [InlineData(EndX + 24d, TimelineTarget.End)]
    public void HandlesOutsideSelection_WinOverPlayheadOnTheSameEdge(double pointerX, TimelineTarget expected)
    {
        double playheadX = expected is TimelineTarget.Start ? StartX : EndX;

        Assert.Equal(
            expected,
            TimelineHitTest.Resolve(pointerX, isOverRuler: false, StartX, EndX, playheadX));
    }

    [Theory]
    [InlineData(StartX + 4d, TimelineTarget.Start)]
    [InlineData(EndX - 4d, TimelineTarget.End)]
    [InlineData(StartX + 20d, TimelineTarget.Playhead)]
    [InlineData(StartX - 40d, TimelineTarget.Playhead)]
    public void WithoutPlayheadNearby_EdgesKeepSmallInnerZone(double pointerX, TimelineTarget expected)
    {
        Assert.Equal(
            expected,
            TimelineHitTest.Resolve(pointerX, isOverRuler: false, StartX, EndX, playheadX: 300d));
    }

    [Fact]
    public void NarrowSelection_KeepsBothHandlesReachable()
    {
        Assert.Equal(TimelineTarget.Start, TimelineHitTest.Resolve(95d, false, 100d, 102d, playheadX: 400d));
        Assert.Equal(TimelineTarget.End, TimelineHitTest.Resolve(107d, false, 100d, 102d, playheadX: 400d));
    }
}

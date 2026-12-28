using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TimelineRulerTests
{
    [Theory]
    [InlineData(1d)]
    [InlineData(3.4d)]
    [InlineData(6.023d)]
    [InlineData(372.48d)]
    [InlineData(8130.5d)]
    [InlineData(200_000d)]
    public void Labels_NeverRepeatOrOverlap(double duration)
    {
        const double width = 1112d;
        double pixelsPerSecond = width / duration;
        RulerScale scale = TimelineRuler.ChooseScale(pixelsPerSecond, duration);
        List<string> labels = [];
        for (int index = 0; index * scale.Major <= duration; index++)
        {
            labels.Add(TimelineRuler.FormatLabel(index * scale.Major, scale, duration));
        }

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
        Assert.True(scale.Major * pixelsPerSecond >= 64d);
        Assert.True(labels.Count >= 2);
    }

    [Theory]
    [InlineData(2.5d, 0.5d, 3.4d, "0:02.5")]
    [InlineData(150d, 30d, 372d, "2:30")]
    [InlineData(300d, 900d, 8130d, "0:05:00")]
    [InlineData(4500d, 900d, 8130d, "1:15:00")]
    public void FormatLabel_MatchesDesign(double seconds, double major, double duration, string expected)
    {
        Assert.Equal(expected, TimelineRuler.FormatLabel(seconds, new RulerScale(major, 10), duration));
    }

    [Fact]
    public void GetTick_MarksMajorAndMiddle()
    {
        RulerScale scale = new(30d, 10);

        Assert.Equal(RulerTick.Major, TimelineRuler.GetTick(20, scale));
        Assert.Equal(RulerTick.Middle, TimelineRuler.GetTick(15, scale));
        Assert.Equal(RulerTick.Minor, TimelineRuler.GetTick(13, scale));
    }
}

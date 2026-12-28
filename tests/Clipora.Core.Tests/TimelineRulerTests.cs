using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class TimelineRulerTests
{
    [Theory]
    [InlineData(1d)]
    [InlineData(6.023d)]
    [InlineData(15d)]
    [InlineData(298.433d)]
    [InlineData(7200d)]
    [InlineData(360_000d)]
    public void Labels_NeverRepeatAndStayWithinLimit(double duration)
    {
        double interval = TimelineRuler.ChooseInterval(duration, 10d);
        List<string> labels = [];
        for (int index = 0; index * interval <= duration; index++)
        {
            labels.Add(TimelineRuler.FormatLabel(index * interval, interval));
        }

        Assert.Equal(labels.Count, labels.Distinct(StringComparer.Ordinal).Count());
        Assert.InRange(labels.Count, 2, 11);
    }

    [Theory]
    [InlineData(0.5d, 0.5d, "00:00.5")]
    [InlineData(59.96d, 0.5d, "01:00.0")]
    [InlineData(90d, 30d, "01:30")]
    [InlineData(3661d, 60d, "01:01:01")]
    [InlineData(double.NaN, 1d, "00:00")]
    public void FormatLabel_ShowsTenthsOnlyForFractionalStep(double seconds, double interval, string expected)
    {
        Assert.Equal(expected, TimelineRuler.FormatLabel(seconds, interval));
    }
}

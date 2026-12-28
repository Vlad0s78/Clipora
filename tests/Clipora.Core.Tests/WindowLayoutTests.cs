using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class WindowLayoutTests
{
    [Fact]
    public void FitToScreen_KeepsWindowThatFits()
    {
        Assert.Equal(
            (100, 80, 1160, 780),
            WindowLayout.FitToScreen((100, 80, 1160, 780), (0, 0, 1920, 1032)));
    }

    // Ноутбук 1920 × 1080 с масштабом 150 %: окну по умолчанию нужно 1740 × 1170.
    [Fact]
    public void FitToScreen_ShrinksAndMovesWindowTallerThanTheScreen()
    {
        Assert.Equal(
            (180, 0, 1740, 1008),
            WindowLayout.FitToScreen((260, 130, 1740, 1170), (0, 0, 1920, 1008)));
    }

    [Fact]
    public void FitToScreen_WorksOnMonitorToTheLeft()
    {
        Assert.Equal(
            (-1920, 40, 1160, 780),
            WindowLayout.FitToScreen((-2500, 40, 1160, 780), (-1920, 0, 1920, 1040)));
    }
}

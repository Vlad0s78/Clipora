using System.Globalization;

namespace Clipora.Core.Models;

/// <summary>
/// A labelled step of the ruler and the number of ticks it is divided into.
/// </summary>
public readonly record struct RulerScale(double Major, int Divisions)
{
    public double Minor => Major / Divisions;
}

public enum RulerTick
{
    Minor,
    Middle,
    Major,
}

/// <summary>
/// Picks readable ruler steps and formats their labels.
/// </summary>
public static class TimelineRuler
{
    private const double MinimumLabelSpacing = 64d;
    private const double MinimumHourLabelSpacing = 80d;
    private const double Hour = 3600d;

    private static readonly RulerScale[] Scales =
    [
        new(0.1d, 10), new(0.5d, 10), new(1d, 10), new(2d, 10), new(5d, 10), new(10d, 10), new(20d, 10),
        new(30d, 10), new(60d, 12), new(120d, 12), new(300d, 10), new(600d, 10), new(900d, 6), new(1800d, 6),
        new(Hour, 6), new(2d * Hour, 6), new(6d * Hour, 6), new(12d * Hour, 6), new(24d * Hour, 6),
    ];

    public static RulerScale ChooseScale(double pixelsPerSecond, double duration)
    {
        double spacing = duration >= Hour ? MinimumHourLabelSpacing : MinimumLabelSpacing;
        foreach (RulerScale scale in Scales)
        {
            if (scale.Major * pixelsPerSecond >= spacing)
            {
                return scale;
            }
        }

        return Scales[^1];
    }

    public static RulerTick GetTick(long index, RulerScale scale)
    {
        if (index % scale.Divisions == 0)
        {
            return RulerTick.Major;
        }

        return scale.Divisions % 2 == 0 && index % (scale.Divisions / 2) == 0
            ? RulerTick.Middle
            : RulerTick.Minor;
    }

    // Доли секунды видны только при дробном шаге, а часы у длинного файла пишутся всегда, иначе подписи скачут.
    public static string FormatLabel(double seconds, RulerScale scale, double duration)
    {
        long tenths = (long)Math.Round(Math.Max(0d, seconds) * 10d, MidpointRounding.AwayFromZero);
        long whole = tenths / 10;
        long minutes = whole / 60 % 60;
        string label = duration >= Hour
            ? string.Create(CultureInfo.InvariantCulture, $"{whole / 3600}:{minutes:00}:{whole % 60:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{whole / 60}:{whole % 60:00}");
        return scale.Major < 1d
            ? string.Create(CultureInfo.InvariantCulture, $"{label}.{tenths % 10}")
            : label;
    }
}

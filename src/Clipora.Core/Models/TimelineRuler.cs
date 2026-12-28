using System.Globalization;

namespace Clipora.Core.Models;

/// <summary>
/// Picks readable ruler steps and formats their labels.
/// </summary>
public static class TimelineRuler
{
    private static readonly double[] Intervals =
    [
        0.1d, 0.2d, 0.5d,
        1d, 2d, 5d, 10d, 15d, 30d,
        60d, 120d, 300d, 600d, 900d, 1800d,
        3600d, 7200d, 18000d, 36000d,
    ];

    /// <summary>
    /// Returns the smallest step that needs no more than <paramref name="maximumLabels"/> intervals.
    /// </summary>
    public static double ChooseInterval(double durationSeconds, double maximumLabels)
    {
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0d)
        {
            return Intervals[0];
        }

        double minimumInterval = durationSeconds / Math.Max(1d, maximumLabels);
        foreach (double interval in Intervals)
        {
            if (interval >= minimumInterval)
            {
                return interval;
            }
        }

        double largest = Intervals[^1];
        return Math.Ceiling(minimumInterval / largest) * largest;
    }

    // Доли секунды показываются только при дробном шаге, иначе соседние подписи совпадают.
    public static string FormatLabel(double seconds, double interval)
    {
        double value = double.IsFinite(seconds) ? Math.Max(0d, seconds) : 0d;
        bool showsTenths = interval < 1d;
        long tenths = (long)Math.Round(value * 10d, MidpointRounding.AwayFromZero);
        long wholeSeconds = showsTenths ? tenths / 10 : (long)Math.Floor(value + 0.000001d);
        long hours = wholeSeconds / 3600;
        long minutes = wholeSeconds / 60 % 60;
        string label = hours > 0
            ? $"{hours:00}:{minutes:00}:{wholeSeconds % 60:00}"
            : $"{minutes:00}:{wholeSeconds % 60:00}";
        return showsTenths
            ? string.Create(CultureInfo.InvariantCulture, $"{label}.{tenths % 10}")
            : label;
    }
}

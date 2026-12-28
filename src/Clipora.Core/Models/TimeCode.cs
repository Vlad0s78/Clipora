using System.Globalization;

namespace Clipora.Core.Models;

/// <summary>
/// Reads and writes times the way the timeline shows them: 2:31.20 or 1:10:10.40.
/// </summary>
public static class TimeCode
{
    private const int MaximumParts = 3;

    public static string Format(double seconds)
    {
        long hundredths = ToHundredths(seconds);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{FormatWhole(hundredths / 100)}.{hundredths % 100:00}");
    }

    public static string FormatShort(double seconds)
    {
        return FormatWhole(ToHundredths(seconds) / 100);
    }

    public static bool TryParse(string? text, out double seconds)
    {
        seconds = 0d;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string[] parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > MaximumParts)
        {
            return false;
        }

        double total = 0d;
        foreach (string part in parts)
        {
            if (!double.TryParse(
                    part,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out double value) ||
                !double.IsFinite(value))
            {
                return false;
            }

            total = total * 60d + value;
        }

        seconds = total;
        return true;
    }

    private static long ToHundredths(double seconds)
    {
        return double.IsFinite(seconds)
            ? (long)Math.Round(Math.Max(0d, seconds) * 100d, MidpointRounding.AwayFromZero)
            : 0L;
    }

    private static string FormatWhole(long totalSeconds)
    {
        long hours = totalSeconds / 3600;
        long minutes = totalSeconds / 60 % 60;
        long seconds = totalSeconds % 60;
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}");
    }
}

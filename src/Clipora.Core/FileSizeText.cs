using System.Globalization;

namespace Clipora.Core;

public enum FileSizeUnit
{
    Megabytes,
    Gigabytes,
}

/// <summary>
/// Rounds a size the way the interface shows it: 24, 4.1 or 1.2 with a unit.
/// </summary>
public readonly record struct FileSizeText(string Number, FileSizeUnit Unit)
{
    private const double Megabyte = 1024d * 1024d;
    private const double GigabyteThreshold = 1000d;
    private const double WholeNumberThreshold = 9.95d;

    public static FileSizeText Create(long bytes, CultureInfo culture)
    {
        double megabytes = Math.Max(0L, bytes) / Megabyte;
        if (Math.Round(megabytes) >= GigabyteThreshold)
        {
            return new FileSizeText((megabytes / 1024d).ToString("0.0", culture), FileSizeUnit.Gigabytes);
        }

        // Даже крошечный файл не показывается как «0 МБ».
        string number = megabytes >= WholeNumberThreshold
            ? Math.Round(megabytes).ToString("0", culture)
            : Math.Max(0.1d, megabytes).ToString("0.0", culture);
        return new FileSizeText(number, FileSizeUnit.Megabytes);
    }
}

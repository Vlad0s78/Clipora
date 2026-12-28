namespace Clipora.Core.Models;

/// <summary>
/// The visible part of the file and its mapping to pixels.
/// </summary>
public readonly record struct TimelineViewport(double Start, double End, double Duration)
{
    private const double WholeFileTolerance = 0.01d;

    public double Length => End - Start;

    public bool IsZoomed => Length < Duration - WholeFileTolerance;

    public static TimelineViewport Whole(double duration)
    {
        duration = Math.Max(0d, duration);
        return new TimelineViewport(0d, duration, duration);
    }

    public double PixelsPerSecond(double width)
    {
        return Length > 0d ? width / Length : 0d;
    }

    public double ToX(double seconds, double width)
    {
        return (seconds - Start) * PixelsPerSecond(width);
    }

    public double ToSeconds(double x, double width)
    {
        return width > 0d ? Start + x / width * Length : Start;
    }

    public TimelineViewport Show(double start, double end)
    {
        double length = Math.Clamp(end - start, GetMinimumLength(), Duration);
        double clampedStart = Math.Clamp(start, 0d, Duration - length);
        return this with { Start = clampedStart, End = clampedStart + length };
    }

    public TimelineViewport Scroll(double seconds)
    {
        return Show(Start + seconds, End + seconds);
    }

    /// <summary>
    /// Changes the visible length and keeps the moment under <paramref name="x"/> in place.
    /// </summary>
    public TimelineViewport Zoom(double factor, double x, double width)
    {
        if (width <= 0d)
        {
            return this;
        }

        double anchor = ToSeconds(x, width);
        double length = Math.Clamp(Length * factor, GetMinimumLength(), Duration);
        double start = anchor - length * (x / width);
        return Show(start, start + length);
    }

    public TimelineViewport BringIntoView(double seconds)
    {
        return seconds < Start || seconds > End
            ? Show(seconds - Length / 2d, seconds + Length / 2d)
            : this;
    }

    // Одна секунда на всю ширину, а для совсем коротких файлов четверть длительности.
    private double GetMinimumLength()
    {
        return Math.Min(1d, Duration / 4d);
    }
}

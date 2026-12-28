namespace Clipora.Core.Models;

public static class TrimSelectionMath
{
    public const double MinimumSelectionSeconds = 0.1d;

    private const double PlaybackEdgeToleranceSeconds = 0.05d;

    public static (double Start, double End) Normalize(double start, double end, double duration)
    {
        duration = NormalizeDuration(duration);
        start = ClampPosition(start, duration);
        end = ClampPosition(end, duration);

        if (end < start)
        {
            (start, end) = (end, start);
        }

        double minimum = Math.Min(MinimumSelectionSeconds, duration);
        if (end - start >= minimum)
        {
            return (start, end);
        }

        end = Math.Min(duration, start + minimum);
        start = Math.Max(0d, end - minimum);
        return (start, end);
    }

    public static double ClampStart(double value, double end, double duration)
    {
        duration = NormalizeDuration(duration);
        end = ClampPosition(end, duration);
        double minimum = Math.Min(MinimumSelectionSeconds, duration);
        return Math.Clamp(NormalizeValue(value), 0d, Math.Max(0d, end - minimum));
    }

    public static double ClampEnd(double value, double start, double duration)
    {
        duration = NormalizeDuration(duration);
        start = ClampPosition(start, duration);
        double minimum = Math.Min(MinimumSelectionSeconds, duration);
        return Math.Clamp(NormalizeValue(value), Math.Min(duration, start + minimum), duration);
    }

    public static double ClampPosition(double value, double duration)
    {
        duration = NormalizeDuration(duration);
        return Math.Clamp(NormalizeValue(value), 0d, duration);
    }

    /// <summary>
    /// Moves the start to <paramref name="position"/>. A position at or after the end opens a new
    /// selection that lasts until the end of the video.
    /// </summary>
    public static (double Start, double End) SetStart(double position, double end, double duration)
    {
        position = ClampPosition(position, duration);
        end = ClampPosition(end, duration);
        return Normalize(position, position >= end ? duration : end, duration);
    }

    /// <summary>
    /// Moves the end to <paramref name="position"/>. A position at or before the start opens a new
    /// selection that begins with the video.
    /// </summary>
    public static (double Start, double End) SetEnd(double position, double start, double duration)
    {
        position = ClampPosition(position, duration);
        start = ClampPosition(start, duration);
        return Normalize(position <= start ? 0d : start, position, duration);
    }

    /// <summary>
    /// Keeps a playhead that was inside the selection inside it. A playhead the user parked outside stays put.
    /// </summary>
    public static double FollowSelection(
        double playhead,
        double previousStart,
        double previousEnd,
        double start,
        double end)
    {
        bool wasInside = playhead >= previousStart && playhead <= previousEnd;
        return wasInside && end >= start ? Math.Clamp(playhead, start, end) : playhead;
    }

    /// <summary>
    /// Playback that has reached the end of the selection starts over; any other position is kept.
    /// </summary>
    public static double ResolvePlaybackStart(double position, double start, double end, double duration)
    {
        bool isAtSelectionEnd = Math.Abs(position - end) <= PlaybackEdgeToleranceSeconds;
        bool isAtVideoEnd = position >= duration - PlaybackEdgeToleranceSeconds;
        return isAtSelectionEnd || isAtVideoEnd ? start : position;
    }

    public static string FormatTimestamp(TimeSpan timestamp)
    {
        timestamp = timestamp < TimeSpan.Zero ? TimeSpan.Zero : timestamp;
        long hours = (long)timestamp.TotalHours;
        return hours > 0
            ? $"{hours:00}:{timestamp.Minutes:00}:{timestamp.Seconds:00}.{timestamp.Milliseconds:000}"
            : $"{timestamp.Minutes:00}:{timestamp.Seconds:00}.{timestamp.Milliseconds:000}";
    }

    private static double NormalizeDuration(double duration)
    {
        return double.IsFinite(duration) && duration > 0d ? duration : 0d;
    }

    private static double NormalizeValue(double value)
    {
        return double.IsFinite(value) ? value : 0d;
    }
}

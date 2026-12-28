namespace Clipora.Core;

/// <summary>
/// Describes how precisely a fragment can be cut without re-encoding.
/// </summary>
public static class TrimAccuracyPolicy
{
    private static readonly TimeSpan NoticeableShift = TimeSpan.FromSeconds(0.1d);

    // MP4 и MOV прячут лишнее начало списком монтажа, остальные контейнеры показывают его зрителю.
    public static bool StartsAtKeyframe(string extension)
    {
        ArgumentNullException.ThrowIfNull(extension);
        return !extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".mov", StringComparison.OrdinalIgnoreCase);
    }

    public static TimeSpan GetVisibleShift(TimeSpan requestedStart, TimeSpan? keyframe)
    {
        if (keyframe is not { } actualStart)
        {
            return TimeSpan.Zero;
        }

        TimeSpan shift = requestedStart - actualStart;
        return shift >= NoticeableShift ? shift : TimeSpan.Zero;
    }
}

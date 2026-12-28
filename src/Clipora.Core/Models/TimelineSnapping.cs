namespace Clipora.Core.Models;

public enum SnapReason
{
    None,
    Playhead,
    Keyframe,
    FileStart,
    FileEnd,
}

public readonly record struct SnapResult(double Seconds, SnapReason Reason);

/// <summary>
/// Pulls a dragged edge to nearby moments: the playhead, keyframes and both ends of the file.
/// </summary>
public static class TimelineSnapping
{
    public const double DistancePixels = 8d;
    public const double MinimumKeyframeGapPixels = 24d;

    public static SnapResult Resolve(
        double seconds,
        double playhead,
        double duration,
        KeyframeIndex keyframes,
        double pixelsPerSecond,
        bool alwaysUseKeyframes)
    {
        ArgumentNullException.ThrowIfNull(keyframes);
        if (pixelsPerSecond <= 0d)
        {
            return new SnapResult(seconds, SnapReason.None);
        }

        SnapResult best = new(seconds, SnapReason.None);
        double bestDistance = DistancePixels / pixelsPerSecond;

        double? before = keyframes.FindBefore(seconds);
        double? after = keyframes.FindAfter(seconds);

        // На общем плане ключевые кадры стоят слишком часто: край цеплялся бы за них постоянно.
        bool usesKeyframes = alwaysUseKeyframes ||
            before is { } previous && after is { } next &&
            (next - previous) * pixelsPerSecond >= MinimumKeyframeGapPixels;
        if (usesKeyframes)
        {
            Consider(before, SnapReason.Keyframe);
            Consider(after, SnapReason.Keyframe);
        }

        Consider(playhead, SnapReason.Playhead);
        Consider(0d, SnapReason.FileStart);
        Consider(duration, SnapReason.FileEnd);
        return best;

        void Consider(double? target, SnapReason reason)
        {
            if (target is { } value && Math.Abs(value - seconds) < bestDistance)
            {
                bestDistance = Math.Abs(value - seconds);
                best = new SnapResult(value, reason);
            }
        }
    }
}

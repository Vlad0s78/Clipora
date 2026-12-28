namespace Clipora.Core.Models;

public enum TimelineTarget
{
    None,
    Start,
    End,
    Playhead,
}

/// <summary>
/// Resolves what a pointer grabs on the timeline. Edge handles sit outside the selection, so a playhead
/// standing exactly on an edge can always be grabbed: from the ruler or from the inner side of that edge.
/// </summary>
public static class TimelineHitTest
{
    public const double HandleOuterReach = 24d;
    public const double HandleInnerReach = 5d;
    public const double PlayheadReach = 7d;

    public static TimelineTarget Resolve(
        double pointerX,
        bool isOverRuler,
        double startX,
        double endX,
        double playheadX)
    {
        // Линейка всегда принадлежит плейхеду: здесь ручки краёв не мешают.
        if (isOverRuler)
        {
            return TimelineTarget.Playhead;
        }

        if (pointerX >= startX && pointerX <= endX && IsNearPlayhead(pointerX, playheadX))
        {
            return TimelineTarget.Playhead;
        }

        double innerReach = Math.Min(HandleInnerReach, Math.Max(0d, endX - startX) / 4d);
        if (pointerX >= startX - HandleOuterReach && pointerX <= startX + innerReach)
        {
            return TimelineTarget.Start;
        }

        if (pointerX >= endX - innerReach && pointerX <= endX + HandleOuterReach)
        {
            return TimelineTarget.End;
        }

        return TimelineTarget.Playhead;
    }

    public static bool IsNearPlayhead(double pointerX, double playheadX)
    {
        return Math.Abs(pointerX - playheadX) <= PlayheadReach;
    }
}

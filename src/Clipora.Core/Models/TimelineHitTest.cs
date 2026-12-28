namespace Clipora.Core.Models;

public enum TimelineTarget
{
    None,
    Start,
    End,
    Playhead,
    Selection,
}

/// <summary>
/// Resolves what a pointer grabs on the strip. The ruler belongs to the playhead and the handles stand
/// outside the fragment, so a playhead placed exactly on an edge never competes with a handle.
/// </summary>
public static class TimelineHitTest
{
    public const double HandleOuterReach = 20d;
    public const double HandleInnerReach = 4d;
    public const double PlayheadReach = 14d;

    public static TimelineTarget ResolveStrip(double pointerX, double startX, double endX)
    {
        // У фрагмента в несколько пикселей внутренние зоны не должны перекрывать друг друга.
        double innerReach = Math.Min(HandleInnerReach, Math.Max(0d, endX - startX) / 2d);
        if (pointerX >= startX - HandleOuterReach && pointerX <= startX + innerReach)
        {
            return TimelineTarget.Start;
        }

        return pointerX >= endX - innerReach && pointerX <= endX + HandleOuterReach
            ? TimelineTarget.End
            : TimelineTarget.Playhead;
    }

    /// <summary>
    /// Offset kept while dragging, so that a playhead grabbed by its flag does not jump under the pointer.
    /// </summary>
    public static double GetPlayheadOffset(double pointerX, double playheadX)
    {
        double offset = pointerX - playheadX;
        return Math.Abs(offset) <= PlayheadReach ? offset : 0d;
    }
}

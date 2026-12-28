namespace Clipora.Core.Models;

public enum TimeField
{
    Start,
    Length,
    End,
}

public enum TimeFieldError
{
    None,
    InvalidFormat,
    StartAfterEnd,
    TooShort,
}

/// <summary>
/// Result of typing a time. <see cref="WasLimited"/> means the value was past the end of the file.
/// </summary>
public readonly record struct TimeFieldResult(TrimSelection Selection, TimeFieldError Error, bool WasLimited);

public static class TimeFieldEditor
{
    // Поле показывает сотые доли: повторный ввод показанного числа не должен сдвигать точную границу.
    private const double DisplayTolerance = 0.006d;

    public static TimeFieldResult Apply(
        TimeField field,
        string? text,
        TrimSelection selection,
        double duration)
    {
        if (!TimeCode.TryParse(text, out double value))
        {
            return new TimeFieldResult(selection, TimeFieldError.InvalidFormat, WasLimited: false);
        }

        double start = selection.Start;
        double end = selection.End;
        switch (field)
        {
            case TimeField.Start:
                start = Keep(value, start);
                break;
            case TimeField.End:
                end = Keep(value, end);
                break;
            case TimeField.Length:
                end = Keep(start + value, end);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field), field, null);
        }

        bool wasLimited = end > duration;
        end = Math.Min(end, duration);
        double minimum = Math.Min(TrimSelectionMath.MinimumSelectionSeconds, duration);
        if (end - start < minimum - 0.000001d)
        {
            TimeFieldError error = field is TimeField.Length ? TimeFieldError.TooShort : TimeFieldError.StartAfterEnd;
            return new TimeFieldResult(selection, error, WasLimited: false);
        }

        return new TimeFieldResult(new TrimSelection(start, end), TimeFieldError.None, wasLimited);
    }

    private static double Keep(double value, double current)
    {
        return Math.Abs(value - current) < DisplayTolerance ? current : value;
    }
}

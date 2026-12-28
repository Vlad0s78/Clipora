namespace Clipora.Core.Models;

/// <summary>
/// Sorted keyframe times of a video. The list may cover only the part that has been read so far.
/// </summary>
public sealed class KeyframeIndex
{
    // Время ключевого кадра и границы округляются по-разному, поэтому совпадение проверяется с запасом.
    private const double Tolerance = 0.004d;

    private readonly double[] _times;

    public KeyframeIndex(IEnumerable<double> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        _times = times.Where(static time => double.IsFinite(time)).Select(static time => Math.Max(0d, time))
            .Distinct().Order().ToArray();
    }

    public static KeyframeIndex Empty { get; } = new([]);

    public IReadOnlyList<double> Times => _times;

    public double? AverageInterval => _times.Length > 1 ? (_times[^1] - _times[0]) / (_times.Length - 1) : null;

    public double? FindBefore(double seconds)
    {
        int index = Array.BinarySearch(_times, seconds + Tolerance);
        index = index >= 0 ? index : ~index - 1;
        return index >= 0 ? _times[index] : null;
    }

    public double? FindAfter(double seconds)
    {
        int index = Array.BinarySearch(_times, seconds + Tolerance);
        index = index >= 0 ? index + 1 : ~index;
        return index < _times.Length ? _times[index] : null;
    }
}

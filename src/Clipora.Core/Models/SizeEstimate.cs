namespace Clipora.Core.Models;

/// <summary>
/// Bytes per second produced by the real encoder on a short piece of the video.
/// </summary>
public sealed record SizeSample(double Position, IReadOnlyDictionary<QualityLevel, double> BytesPerSecond);

public static class SizeEstimate
{
    // Битрейт сжатых дорожек известен не всегда. Обычная запись игры или экрана держится около этого значения.
    private const double DefaultAudioBytesPerSecond = 160_000d / 8d;

    /// <summary>
    /// Predicts the encoded size of a fragment, or returns <c>null</c> when nothing has been measured yet.
    /// </summary>
    public static long? Predict(
        IReadOnlyCollection<SizeSample> samples,
        QualityLevel quality,
        TrimSelection selection,
        double audioBytesPerSecond)
    {
        ArgumentNullException.ThrowIfNull(samples);
        double[] inside = samples
            .Where(sample => sample.Position >= selection.Start && sample.Position <= selection.End)
            .Select(sample => sample.BytesPerSecond[quality])
            .ToArray();

        // Замеров внутри фрагмента ещё нет: берутся ближайшие к его середине.
        double center = (selection.Start + selection.End) / 2d;
        double[] rates = inside.Length > 0
            ? inside
            : samples
                .OrderBy(sample => Math.Abs(sample.Position - center))
                .Take(2)
                .Select(sample => sample.BytesPerSecond[quality])
                .ToArray();
        return rates.Length == 0
            ? null
            : (long)((rates.Average() + audioBytesPerSecond) * selection.Length);
    }

    public static long GetSourceSize(VideoFileInfo source, double lengthSeconds)
    {
        ArgumentNullException.ThrowIfNull(source);
        double duration = source.Duration.TotalSeconds;
        return duration <= 0d
            ? source.FileSizeBytes
            : (long)(source.FileSizeBytes * Math.Clamp(lengthSeconds / duration, 0d, 1d));
    }

    public static double GetAudioBytesPerSecond(IEnumerable<AudioStreamInfo> streams)
    {
        ArgumentNullException.ThrowIfNull(streams);
        return streams.Sum(static stream =>
            stream.BitrateBitsPerSecond is { } bitrate ? bitrate / 8d : DefaultAudioBytesPerSecond);
    }

    /// <summary>
    /// Chooses moments to measure: evenly spread and away from both ends of the interval.
    /// </summary>
    public static IReadOnlyList<double> ChoosePositions(TrimSelection interval, int count, double sampleSeconds)
    {
        double usable = Math.Max(0d, interval.Length - sampleSeconds);
        return Enumerable.Range(0, count)
            .Select(index => interval.Start + usable * (index + 0.5d) / count)
            .Distinct()
            .ToArray();
    }
}

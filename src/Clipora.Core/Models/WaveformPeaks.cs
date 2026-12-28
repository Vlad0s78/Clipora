namespace Clipora.Core.Models;

/// <summary>
/// Loudness of the audio track as evenly spaced peaks from 0 to 255.
/// </summary>
public sealed class WaveformPeaks
{
    private readonly byte[] _peaks;

    public WaveformPeaks(byte[] peaks, double peaksPerSecond)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(peaksPerSecond);
        _peaks = peaks;
        PeaksPerSecond = peaksPerSecond;
    }

    public double PeaksPerSecond { get; }

    public int Count => _peaks.Length;

    /// <summary>
    /// Returns the loudest peak of an interval from 0 to 1.
    /// </summary>
    public double GetAmplitude(double startSeconds, double endSeconds)
    {
        int first = Math.Clamp((int)(startSeconds * PeaksPerSecond), 0, _peaks.Length);
        int last = Math.Clamp((int)Math.Ceiling(endSeconds * PeaksPerSecond), first, _peaks.Length);
        if (last == first && first < _peaks.Length)
        {
            last = first + 1;
        }

        byte peak = 0;
        foreach (byte value in _peaks.AsSpan(first, last - first))
        {
            peak = Math.Max(peak, value);
        }

        return peak / 255d;
    }
}

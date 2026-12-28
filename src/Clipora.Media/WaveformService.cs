using System.Buffers.Binary;
using System.Globalization;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.Media;

public sealed class WaveformService : IWaveformService
{
    internal const int SampleRate = 8000;
    internal const int PeaksPerSecond = 100;
    private const int SamplesPerPeak = SampleRate / PeaksPerSecond;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(300);

    private readonly IBundledToolResolver _toolResolver;

    public WaveformService(IBundledToolResolver toolResolver)
    {
        _toolResolver = toolResolver ?? throw new ArgumentNullException(nameof(toolResolver));
    }

    public async Task<WaveformPeaks> ReadAsync(
        string videoPath,
        int audioStreamIndex,
        IProgress<WaveformPeaks>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(videoPath);
        cancellationToken.ThrowIfCancellationRequested();

        PeakAccumulator accumulator = new();
        (int exitCode, string diagnostic) = await MediaProcess.RunAsync(
                MediaProcess.CreateStartInfo(
                    _toolResolver.Resolve().FfmpegPath,
                    CreateArguments(videoPath, audioStreamIndex)),
                output => ReadPeaksAsync(output, accumulator, progress),
                cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0 && accumulator.Count == 0)
        {
            throw new InvalidDataException($"FFmpeg could not read the audio track: {diagnostic}");
        }

        return accumulator.ToPeaks();
    }

    internal static IReadOnlyList<string> CreateArguments(string videoPath, int audioStreamIndex)
    {
        return
        [
            "-hide_banner",
            "-v", "error",
            "-nostdin",
            "-i", Path.GetFullPath(videoPath),
            "-map", string.Create(CultureInfo.InvariantCulture, $"0:{audioStreamIndex}"),
            "-ac", "1",
            "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
            "-f", "s16le",
            "pipe:1",
        ];
    }

    private static async Task ReadPeaksAsync(
        Stream output,
        PeakAccumulator accumulator,
        IProgress<WaveformPeaks>? progress)
    {
        byte[] buffer = new byte[64 * 1024];
        int carried = 0;
        long lastReport = Environment.TickCount64;
        int read;
        while ((read = await output.ReadAsync(buffer.AsMemory(carried)).ConfigureAwait(false)) > 0)
        {
            int available = carried + read;
            int complete = available - available % sizeof(short);
            accumulator.Add(buffer.AsSpan(0, complete));
            carried = available - complete;
            if (carried > 0)
            {
                buffer[0] = buffer[complete];
            }

            if (progress is not null && Environment.TickCount64 - lastReport >= ReportInterval.TotalMilliseconds)
            {
                lastReport = Environment.TickCount64;
                progress.Report(accumulator.ToPeaks());
            }
        }
    }

    internal sealed class PeakAccumulator
    {
        private readonly List<ushort> _peaks = [];
        private int _samples;
        private int _current;

        public int Count => _peaks.Count;

        public void Add(ReadOnlySpan<byte> pcm)
        {
            for (int offset = 0; offset + 1 < pcm.Length; offset += sizeof(short))
            {
                int sample = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(pcm[offset..]));
                _current = Math.Max(_current, sample);
                if (++_samples == SamplesPerPeak)
                {
                    _peaks.Add((ushort)_current);
                    _samples = 0;
                    _current = 0;
                }
            }
        }

        // Тихую запись иначе не разглядеть, поэтому высота считается от самого громкого места файла.
        public WaveformPeaks ToPeaks()
        {
            int loudest = _peaks.Count > 0 ? Math.Max((int)_peaks.Max(), 1) : 1;
            byte[] normalized = new byte[_peaks.Count];
            for (int index = 0; index < normalized.Length; index++)
            {
                normalized[index] = (byte)(_peaks[index] * 255 / loudest);
            }

            return new WaveformPeaks(normalized, PeaksPerSecond);
        }
    }
}

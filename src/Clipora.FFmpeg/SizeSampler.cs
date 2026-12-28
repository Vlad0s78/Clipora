using System.Diagnostics;
using System.Globalization;
using System.Text;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.FFmpeg;

public sealed class SizeSampler : ISizeSampler
{
    public const double SampleSeconds = 1.5d;

    // Кодировщики ставят опорный кадр примерно раз в 250 кадров, а каждый замер начинается с него.
    // Без поправки короткий замер завышал бы размер в несколько раз.
    internal const int FramesPerKeyframe = 250;

    private static readonly QualityLevel[] Levels = Enum.GetValues<QualityLevel>();

    private readonly IBundledToolResolver _toolResolver;
    private readonly IEncoderDetector _encoderDetector;

    public SizeSampler(IBundledToolResolver toolResolver, IEncoderDetector encoderDetector)
    {
        _toolResolver = toolResolver ?? throw new ArgumentNullException(nameof(toolResolver));
        _encoderDetector = encoderDetector ?? throw new ArgumentNullException(nameof(encoderDetector));
    }

    public async Task<SizeSample> MeasureAsync(
        VideoFileInfo source,
        double positionSeconds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        IReadOnlyList<EncoderCapability> capabilities =
            await _encoderDetector.DetectAsync(cancellationToken).ConfigureAwait(false);
        EncoderCapability encoder = capabilities.FirstOrDefault(static capability => capability.IsAvailable)
            ?? throw new InvalidOperationException("No supported video encoder is available.");

        string directory = Path.Combine(Path.GetTempPath(), $"clipora-size-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            bool isMeasured = false;
            foreach (SampleAttempt attempt in CreateAttempts(encoder, source))
            {
                isMeasured = await TryRunAsync(source, positionSeconds, attempt, directory, cancellationToken)
                    .ConfigureAwait(false);
                if (isMeasured)
                {
                    break;
                }
            }

            if (!isMeasured)
            {
                throw new InvalidOperationException("The size of the encoded video could not be measured.");
            }

            double framesPerSecond = source.PrimaryVideoStream?.FramesPerSecond is > 0d and var value ? value : 30d;
            Dictionary<QualityLevel, double> rates = [];
            foreach (QualityLevel level in Levels)
            {
                string report = await File.ReadAllTextAsync(GetReportPath(directory, level), cancellationToken)
                    .ConfigureAwait(false);
                rates[level] = CalculateBytesPerSecond(ParsePacketSizes(report), framesPerSecond);
            }

            return new SizeSample(positionSeconds + SampleSeconds / 2d, rates);
        }
        finally
        {
            TryDeleteDirectory(directory);
        }
    }

    // Порядок тот же, что при сохранении: видеокарта, она же без своего декодера, затем процессор.
    internal static IReadOnlyList<SampleAttempt> CreateAttempts(EncoderCapability encoder, VideoFileInfo source)
    {
        // Программный кодировщик занимает много памяти, поэтому уровни качества меряются по одному.
        if (!encoder.IsHardwareAccelerated)
        {
            return [new SampleAttempt(encoder, UsesHardwareDecoding: false, IsParallel: false)];
        }

        List<SampleAttempt> attempts = [];
        if (HardwareDecodingPolicy.IsSupported(encoder.EncoderName, source))
        {
            attempts.Add(new SampleAttempt(encoder, UsesHardwareDecoding: true, IsParallel: true));
        }

        // Старые драйверы разрешают два-три сеанса кодирования сразу, и один из них может занимать запись экрана.
        attempts.Add(new SampleAttempt(encoder, UsesHardwareDecoding: false, IsParallel: true));
        attempts.Add(new SampleAttempt(encoder, UsesHardwareDecoding: false, IsParallel: false));
        attempts.Add(new SampleAttempt(EncoderDetector.SoftwareFallback, UsesHardwareDecoding: false, IsParallel: false));
        return attempts;
    }

    internal static IReadOnlyList<string> CreateArguments(
        VideoFileInfo source,
        double positionSeconds,
        SampleAttempt attempt,
        IReadOnlyList<QualityLevel> levels,
        string directory)
    {
        string encoderName = attempt.Encoder.EncoderName;
        string? pixelFormat = PixelFormatPolicy.ResolveConversion(
            encoderName,
            source.PrimaryVideoStream?.PixelFormat);
        List<string> arguments = ["-hide_banner", "-v", "error", "-nostdin", "-y"];
        if (attempt.UsesHardwareDecoding)
        {
            arguments.AddRange(VideoEncoderArguments.CreateHardwareDecoding(source, pixelFormat));
        }

        arguments.AddRange(
        [
            "-ss", Format(Math.Max(0d, positionSeconds)),
            "-t", Format(SampleSeconds),
            "-i", source.Path,
        ]);

        // framecrc вместо видео записывает размер каждого кадра, поэтому на диск почти ничего не попадает.
        foreach (QualityLevel level in levels)
        {
            arguments.AddRange(["-map", "0:V:0"]);
            arguments.AddRange(VideoEncoderArguments.Create(encoderName, level, attempt.Encoder.UsesBasicOptions));
            if (pixelFormat is not null)
            {
                arguments.AddRange(["-pix_fmt", pixelFormat]);
            }

            arguments.AddRange(["-f", "framecrc", GetReportPath(directory, level)]);
        }

        return arguments;
    }

    internal static IReadOnlyList<int> ParsePacketSizes(string report)
    {
        List<int> sizes = [];
        foreach (string line in report.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
            if (!line.StartsWith('#') &&
                fields.Length >= 6 &&
                int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int size))
            {
                sizes.Add(size);
            }
        }

        return sizes;
    }

    internal static double CalculateBytesPerSecond(IReadOnlyList<int> packetSizes, double framesPerSecond)
    {
        if (packetSizes.Count == 0)
        {
            throw new InvalidDataException("The encoder did not produce any packets.");
        }

        if (packetSizes.Count == 1)
        {
            return packetSizes[0] * framesPerSecond;
        }

        double keyframe = packetSizes[0];
        double other = packetSizes.Skip(1).Average();
        return (keyframe / FramesPerKeyframe + other * (FramesPerKeyframe - 1) / FramesPerKeyframe) * framesPerSecond;
    }

    private async Task<bool> TryRunAsync(
        VideoFileInfo source,
        double positionSeconds,
        SampleAttempt attempt,
        string directory,
        CancellationToken cancellationToken)
    {
        if (attempt.IsParallel)
        {
            return await TryRunAsync(source, positionSeconds, attempt, Levels, directory, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (QualityLevel level in Levels)
        {
            if (!await TryRunAsync(source, positionSeconds, attempt, [level], directory, cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> TryRunAsync(
        VideoFileInfo source,
        double positionSeconds,
        SampleAttempt attempt,
        IReadOnlyList<QualityLevel> levels,
        string directory,
        CancellationToken cancellationToken)
    {
        string ffmpegPath = _toolResolver.Resolve().FfmpegPath;
        ProcessStartInfo startInfo = new()
        {
            FileName = ffmpegPath,
            WorkingDirectory = Path.GetDirectoryName(ffmpegPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in CreateArguments(
                     source,
                     positionSeconds,
                     attempt,
                     levels,
                     directory))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Unable to start FFmpeg at '{ffmpegPath}'.");
        ChildProcessJob.Shared.Attach(process);
        Task<string> diagnosticTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            // Замер не должен мешать предпросмотру.
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception exception) when (exception is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ProcessTermination.TryKill(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        await diagnosticTask.ConfigureAwait(false);
        return process.ExitCode == 0 && levels.All(level => File.Exists(GetReportPath(directory, level)));
    }

    private static string GetReportPath(string directory, QualityLevel level)
    {
        return Path.Combine(directory, $"{level}.txt");
    }

    private static string Format(double seconds)
    {
        return seconds.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal readonly record struct SampleAttempt(
        EncoderCapability Encoder,
        bool UsesHardwareDecoding,
        bool IsParallel);
}

using System.Globalization;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.FFmpeg;

public sealed class FFmpegCommandBuilder : IFFmpegCommandBuilder
{
    private const string AacBitrate = "128k";
    private static readonly TimeSpan KeyframeSeekMargin = TimeSpan.FromMilliseconds(1);

    private readonly IBundledToolResolver _toolResolver;

    public FFmpegCommandBuilder(IBundledToolResolver toolResolver)
    {
        _toolResolver = toolResolver ?? throw new ArgumentNullException(nameof(toolResolver));
    }

    public FfmpegCommand Build(EncodeJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        ValidateJob(job);

        string inputPath = Path.GetFullPath(job.InputPath);
        string temporaryOutputPath = Path.GetFullPath(job.TemporaryOutputPath);

        List<string> arguments =
        [
            "-hide_banner",
            "-progress",
            "pipe:1",
            "-nostats",
            "-n",
        ];

        string? pixelFormat = IsStreamCopy(job.Mode)
            ? null
            : PixelFormatPolicy.ResolveConversion(
                job.Encoder!.EncoderName,
                job.Source.PrimaryVideoStream?.PixelFormat);
        if (job.UseHardwareDecoding)
        {
            arguments.AddRange(VideoEncoderArguments.CreateHardwareDecoding(job.Source, pixelFormat));
        }

        if (job.Mode is EncodeMode.TrimOnly or EncodeMode.TrimAndCompress)
        {
            arguments.Add("-ss");
            arguments.Add(FormatTime(GetSeekPosition(job)));
        }

        arguments.Add("-i");
        arguments.Add(inputPath);

        if (job.Mode is EncodeMode.TrimOnly or EncodeMode.TrimAndCompress)
        {
            arguments.Add("-t");
            arguments.Add(FormatTime(job.TrimRange!.Duration));
        }

        AddStreamMapping(arguments, job);
        AddMetadataArguments(arguments);

        if (IsStreamCopy(job.Mode))
        {
            arguments.Add("-c");
            arguments.Add("copy");
        }
        else
        {
            arguments.AddRange(VideoEncoderArguments.Create(
                job.Encoder!.EncoderName.ToLowerInvariant(),
                job.Quality,
                job.Encoder.UsesBasicOptions));
            if (pixelFormat is not null)
            {
                arguments.Add("-pix_fmt");
                arguments.Add(pixelFormat);
            }

            AddContainerCompatibilityArguments(arguments, job.Encoder!, job.FinalOutputPath);
            AddAudioArguments(arguments, job);
            AddSubtitleArguments(arguments, job);
        }

        arguments.Add(temporaryOutputPath);

        string executablePath = _toolResolver.Resolve().FfmpegPath;
        return new FfmpegCommand(
            executablePath,
            arguments.AsReadOnly(),
            inputPath,
            temporaryOutputPath);
    }

    private static bool IsStreamCopy(EncodeMode mode)
    {
        return mode is EncodeMode.TrimOnly or EncodeMode.Copy;
    }

    // Время ключевого кадра приходит округлённым. Без запаса FFmpeg мог бы начать с предыдущего ключевого кадра.
    private static TimeSpan GetSeekPosition(EncodeJob job)
    {
        TimeSpan start = job.TrimRange!.Start;
        return job.Mode == EncodeMode.TrimOnly && start > TimeSpan.Zero
            ? start + KeyframeSeekMargin
            : start;
    }

    private static void AddStreamMapping(List<string> arguments, EncodeJob job)
    {
        if (IsStreamCopy(job.Mode))
        {
            AddMap(arguments, "0");
            foreach (AudioStreamInfo stream in job.Source.AudioStreams)
            {
                if (!IsSelected(job, stream))
                {
                    AddMap(arguments, $"-0:{FormatInteger(stream.Index)}");
                }
            }

            return;
        }

        AddMap(arguments, "0:V:0");
        foreach (AudioStreamInfo stream in job.Source.AudioStreams)
        {
            if (IsSelected(job, stream) && OutputStreamPolicy.CanKeepAudio(stream.Codec))
            {
                AddMap(arguments, $"0:{FormatInteger(stream.Index)}");
            }
        }

        foreach (SubtitleStreamInfo stream in job.Source.SubtitleStreams)
        {
            if (ResolveSubtitle(job, stream) is not SubtitleHandling.Skip)
            {
                AddMap(arguments, $"0:{FormatInteger(stream.Index)}");
            }
        }
    }

    private static bool IsSelected(EncodeJob job, AudioStreamInfo stream)
    {
        return job.AudioStreamIndexes?.Contains(stream.Index) ?? true;
    }

    private static void AddMap(List<string> arguments, string stream)
    {
        arguments.Add("-map");
        arguments.Add(stream);
    }

    // Все дорожки одного файла попадают в один контейнер, поэтому способ записи у них общий.
    private static void AddSubtitleArguments(List<string> arguments, EncodeJob job)
    {
        SubtitleHandling handling = job.Source.SubtitleStreams
            .Select(stream => ResolveSubtitle(job, stream))
            .FirstOrDefault(static value => value is not SubtitleHandling.Skip);
        if (handling is SubtitleHandling.Skip)
        {
            return;
        }

        arguments.Add("-c:s");
        arguments.Add(handling is SubtitleHandling.Copy ? "copy" : "mov_text");
    }

    private static SubtitleHandling ResolveSubtitle(EncodeJob job, SubtitleStreamInfo stream)
    {
        return OutputStreamPolicy.ResolveSubtitle(
            stream.Codec,
            Path.GetExtension(job.InputPath),
            Path.GetExtension(job.FinalOutputPath));
    }

    private static void AddContainerCompatibilityArguments(
        List<string> arguments,
        EncoderCapability encoder,
        string outputPath)
    {
        string encoderName = encoder.EncoderName.ToLowerInvariant();
        bool isHevc = encoderName is CompressionProfile.NvidiaHevcEncoder or
            CompressionProfile.IntelHevcEncoder or CompressionProfile.AmdHevcEncoder;
        string outputExtension = Path.GetExtension(outputPath);
        bool usesMp4FamilyContainer = outputExtension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
            outputExtension.Equals(".mov", StringComparison.OrdinalIgnoreCase);

        if (isHevc && usesMp4FamilyContainer)
        {
            arguments.Add("-tag:v");
            arguments.Add("hvc1");
        }
    }

    private static void AddAudioArguments(List<string> arguments, EncodeJob job)
    {
        arguments.Add("-c:a");
        if (CanCopyAudio(job))
        {
            arguments.Add("copy");
            return;
        }

        arguments.Add("aac");
        arguments.Add("-b:a");
        arguments.Add(AacBitrate);
    }

    private static bool CanCopyAudio(EncodeJob job)
    {
        return OutputStreamPolicy.CanCopyAudio(
            job.Source.AudioStreams.Where(stream => IsSelected(job, stream)).Select(static stream => stream.Codec),
            Path.GetExtension(job.InputPath),
            Path.GetExtension(job.FinalOutputPath));
    }

    private static void AddMetadataArguments(List<string> arguments)
    {
        arguments.Add("-map_metadata");
        arguments.Add("0");
        arguments.Add("-map_chapters");
        arguments.Add("0");
    }

    private static void ValidateJob(EncodeJob job)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(job.InputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(job.TemporaryOutputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(job.FinalOutputPath);

        if (PathsEqual(job.InputPath, job.TemporaryOutputPath) ||
            PathsEqual(job.InputPath, job.FinalOutputPath))
        {
            throw new InvalidOperationException("The source file cannot be used as an output file.");
        }

        if (PathsEqual(job.TemporaryOutputPath, job.FinalOutputPath))
        {
            throw new InvalidOperationException("Temporary and final output paths must be different.");
        }

        ArgumentNullException.ThrowIfNull(job.Source);

        bool requiresTrim = job.Mode is EncodeMode.TrimOnly or EncodeMode.TrimAndCompress;
        if (requiresTrim && job.TrimRange is null)
        {
            throw new ArgumentException("A trim range is required for the selected encode mode.", nameof(job));
        }

        if (!requiresTrim && job.TrimRange is not null)
        {
            throw new ArgumentException("A trim range is not valid for the whole file.", nameof(job));
        }

        if (!IsStreamCopy(job.Mode) && job.Encoder is null)
        {
            throw new ArgumentException(
                "An encoder is required for compression.",
                nameof(job));
        }

        if (!IsStreamCopy(job.Mode) && !job.Encoder!.IsAvailable)
        {
            throw new InvalidOperationException(
                $"The video encoder '{job.Encoder.EncoderName}' is not available.");
        }
    }

    private static bool PathsEqual(string first, string second)
    {
        return string.Equals(
            Path.GetFullPath(first),
            Path.GetFullPath(second),
            StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatTime(TimeSpan value)
    {
        return value.TotalSeconds.ToString("0.#######", CultureInfo.InvariantCulture);
    }

    private static string FormatInteger(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}



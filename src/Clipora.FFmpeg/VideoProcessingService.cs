using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.FFmpeg;

public sealed class VideoProcessingService : IVideoProcessingService
{
    private readonly IEncoderDetector _encoderDetector;
    private readonly IFFmpegCommandBuilder _commandBuilder;
    private readonly IFFmpegRunner _runner;
    private readonly IOutputFileService _outputFileService;

    public VideoProcessingService(
        IEncoderDetector encoderDetector,
        IFFmpegCommandBuilder commandBuilder,
        IFFmpegRunner runner,
        IOutputFileService outputFileService)
    {
        _encoderDetector = encoderDetector ?? throw new ArgumentNullException(nameof(encoderDetector));
        _commandBuilder = commandBuilder ?? throw new ArgumentNullException(nameof(commandBuilder));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _outputFileService = outputFileService ?? throw new ArgumentNullException(nameof(outputFileService));
    }

    public async Task<VideoProcessingResult> ProcessAsync(
        VideoFileInfo source,
        EncodeMode mode,
        TrimRange? trimRange = null,
        string? outputDirectory = null,
        IProgress<EncodeProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateRequest(mode, source.Duration, trimRange);
        cancellationToken.ThrowIfCancellationRequested();

        OutputFilePlan plan = _outputFileService.CreatePlan(source.Path, mode, outputDirectory);

        try
        {
            EncoderCapability? encoder = mode == EncodeMode.TrimOnly
                ? null
                : await SelectEncoderAsync(cancellationToken).ConfigureAwait(false);

            EncodeJob job = new(
                plan.SourcePath,
                plan.TemporaryPath,
                plan.FinalPath,
                mode,
                encoder,
                trimRange,
                source,
                UseHardwareDecoding: encoder is not null &&
                    HardwareDecodingPolicy.IsSupported(encoder.EncoderName));
            TimeSpan progressDuration = mode == EncodeMode.Compress
                ? source.Duration
                : trimRange!.Duration;

            EncodeResult result = await RunAsync(job, progressDuration, progress, cancellationToken)
                .ConfigureAwait(false);
            if (ShouldRetryWithSoftwareDecoding(job, result))
            {
                _outputFileService.DeleteTemporaryFile(plan);
                job = job with { UseHardwareDecoding = false };
                result = await RunAsync(job, progressDuration, progress, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!result.IsSuccess)
            {
                throw new InvalidOperationException(
                    $"FFmpeg failed with exit code {result.ExitCode}: {result.StandardError}");
            }

            long outputSize = _outputFileService.GetTemporaryFileSize(plan);

            // Копия не меньше исходника бесполезна. При обрезке её всё равно нужно сохранить: в ней другой фрагмент.
            bool isWorthSaving = mode != EncodeMode.Compress || outputSize < source.FileSizeBytes;
            if (isWorthSaving)
            {
                await _outputFileService.FinalizeAsync(plan, cancellationToken).ConfigureAwait(false);
            }

            return new VideoProcessingResult(
                isWorthSaving ? plan.FinalPath : null,
                outputSize,
                encoder?.EncoderName,
                job.UseHardwareDecoding);
        }
        finally
        {
            _outputFileService.DeleteTemporaryFile(plan);
        }
    }

    private async Task<EncodeResult> RunAsync(
        EncodeJob job,
        TimeSpan progressDuration,
        IProgress<EncodeProgress>? progress,
        CancellationToken cancellationToken)
    {
        EncodeResult result = await _runner.RunAsync(
                _commandBuilder.Build(job),
                progressDuration,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsCancelled
            ? throw new OperationCanceledException("Video processing was cancelled.", cancellationToken)
            : result;
    }

    // Видеокарта умеет декодировать не всё, поэтому сбой повторяется на процессоре. Нехватку места это не исправит.
    private static bool ShouldRetryWithSoftwareDecoding(EncodeJob job, EncodeResult result)
    {
        return job.UseHardwareDecoding &&
            !result.IsSuccess &&
            !result.StandardError.Contains("No space left on device", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<EncoderCapability> SelectEncoderAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<EncoderCapability> capabilities =
            await _encoderDetector.DetectAsync(cancellationToken).ConfigureAwait(false);

        return capabilities.FirstOrDefault(capability => capability.IsAvailable)
            ?? throw new InvalidOperationException("No supported video encoder is available.");
    }

    private static void ValidateRequest(
        EncodeMode mode,
        TimeSpan sourceDuration,
        TrimRange? trimRange)
    {
        if (sourceDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceDuration));
        }

        switch (mode)
        {
            case EncodeMode.Compress when trimRange is not null:
                throw new ArgumentException(
                    "A trim range is not valid for compression-only mode.",
                    nameof(trimRange));
            case EncodeMode.TrimOnly or EncodeMode.TrimAndCompress when trimRange is null:
                throw new ArgumentException(
                    "A trim range is required for the selected mode.",
                    nameof(trimRange));
            case EncodeMode.TrimOnly or EncodeMode.TrimAndCompress
                when trimRange!.End > sourceDuration:
                throw new ArgumentOutOfRangeException(
                    nameof(trimRange),
                    "The trim range must be within the source duration.");
            case EncodeMode.TrimOnly:
            case EncodeMode.Compress:
            case EncodeMode.TrimAndCompress:
                return;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown encode mode.");
        }
    }
}

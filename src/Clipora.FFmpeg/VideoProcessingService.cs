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
        ProcessingRequest request,
        IProgress<EncodeProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.IsStreamCopy)
        {
            OutputFilePlan copyPlan = CreatePlan(request, GetCopyMode(request));
            return (await CopyAsync(request, copyPlan, null, progress, cancellationToken).ConfigureAwait(false))!;
        }

        EncodeMode mode = request.Range is null ? EncodeMode.Compress : EncodeMode.TrimAndCompress;
        EncoderCapability encoder = await SelectEncoderAsync(cancellationToken).ConfigureAwait(false);
        OutputFilePlan plan = CreatePlan(request, mode, encoder.EncoderName);
        try
        {
            string? hardwareFailure = null;
            (EncodeJob job, EncodeResult result) = await EncodeAsync(
                    request,
                    plan,
                    mode,
                    encoder,
                    progress,
                    cancellationToken)
                .ConfigureAwait(false);
            if (IsHardwareEncoderFailure(job, result))
            {
                // Видеокарта занята другой программой или не справилась с этим видео: файл всё равно должен получиться.
                hardwareFailure = result.StandardError;
                _outputFileService.DeleteTemporaryFile(plan);
                encoder = EncoderDetector.SoftwareFallback;
                plan = CreatePlan(request, mode, encoder.EncoderName);
                (job, result) = await EncodeAsync(request, plan, mode, encoder, progress, cancellationToken)
                    .ConfigureAwait(false);
            }

            ThrowIfFailed(result);
            long encodedSize = _outputFileService.GetTemporaryFileSize(plan);
            if (MayExceedSource(request, encodedSize))
            {
                VideoProcessingResult? original = await TryKeepOriginalAsync(
                        request,
                        plan,
                        encodedSize,
                        progress,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (original is not null)
                {
                    return original;
                }
            }

            await _outputFileService.FinalizeAsync(plan, cancellationToken).ConfigureAwait(false);
            return new VideoProcessingResult(
                plan.FinalPath,
                encodedSize,
                encoder.EncoderName,
                job.UseHardwareDecoding,
                HardwareFailure: hardwareFailure);
        }
        finally
        {
            _outputFileService.DeleteTemporaryFile(plan);
        }
    }

    private async Task<(EncodeJob Job, EncodeResult Result)> EncodeAsync(
        ProcessingRequest request,
        OutputFilePlan plan,
        EncodeMode mode,
        EncoderCapability encoder,
        IProgress<EncodeProgress>? progress,
        CancellationToken cancellationToken)
    {
        EncodeJob job = CreateJob(request, plan, mode, encoder) with
        {
            UseHardwareDecoding = HardwareDecodingPolicy.IsSupported(encoder.EncoderName, request.Source),
        };
        EncodeResult result = await RunAsync(job, progress, cancellationToken).ConfigureAwait(false);

        // Видеокарта умеет декодировать не всё, поэтому сбой повторяется на процессоре.
        if (job.UseHardwareDecoding && !result.IsSuccess && !IsDiskFull(result))
        {
            _outputFileService.DeleteTemporaryFile(plan);
            job = job with { UseHardwareDecoding = false };
            result = await RunAsync(job, progress, cancellationToken).ConfigureAwait(false);
        }

        return (job, result);
    }

    // Размер фрагмента внутри исходника известен лишь примерно, поэтому спорный случай решает настоящая копия.
    private static bool MayExceedSource(ProcessingRequest request, long encodedSize)
    {
        const double UncertainShare = 0.8d;
        double length = (request.Range?.Duration ?? request.Source.Duration).TotalSeconds;
        return encodedSize >= SizeEstimate.GetSourceSize(request.Source, length) * UncertainShare;
    }

    private async Task<VideoProcessingResult?> TryKeepOriginalAsync(
        ProcessingRequest request,
        OutputFilePlan encodedPlan,
        long encodedSize,
        IProgress<EncodeProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            OutputFilePlan plan = _outputFileService.CreateAlternativePlan(
                encodedPlan,
                GetCopyMode(request),
                request.FileNameSuffix);
            return await CopyAsync(request, plan, encodedSize, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException)
        {
            // Исходные дорожки не удалось скопировать: остаётся готовый сжатый файл.
            return null;
        }
    }

    // Возвращает null, только если копия вышла больше уже сжатого файла.
    private async Task<VideoProcessingResult?> CopyAsync(
        ProcessingRequest request,
        OutputFilePlan plan,
        long? discardedSize,
        IProgress<EncodeProgress>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            ThrowIfFailed(await RunAsync(
                    CreateJob(request, plan, GetCopyMode(request), encoder: null),
                    progress,
                    cancellationToken)
                .ConfigureAwait(false));
            long size = _outputFileService.GetTemporaryFileSize(plan);
            if (size > discardedSize)
            {
                return null;
            }

            await _outputFileService.FinalizeAsync(plan, cancellationToken).ConfigureAwait(false);
            return new VideoProcessingResult(plan.FinalPath, size, null, false, discardedSize);
        }
        finally
        {
            _outputFileService.DeleteTemporaryFile(plan);
        }
    }

    private static EncodeMode GetCopyMode(ProcessingRequest request)
    {
        return request.Range is null ? EncodeMode.Copy : EncodeMode.TrimOnly;
    }

    private OutputFilePlan CreatePlan(ProcessingRequest request, EncodeMode mode, string? encoderName = null)
    {
        return _outputFileService.CreatePlan(
            request.Source.Path,
            mode,
            request.FileNameSuffix,
            request.OutputDirectory,
            encoderName);
    }

    private static EncodeJob CreateJob(
        ProcessingRequest request,
        OutputFilePlan plan,
        EncodeMode mode,
        EncoderCapability? encoder)
    {
        return new EncodeJob(
            plan.SourcePath,
            plan.TemporaryPath,
            plan.FinalPath,
            mode,
            encoder,
            request.Range,
            request.Source,
            Quality: request.Quality,
            AudioStreamIndexes: request.AudioStreamIndexes);
    }

    private static void ThrowIfFailed(EncodeResult result)
    {
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(
                $"FFmpeg failed with exit code {result.ExitCode}: {result.StandardError}");
        }
    }

    private async Task<EncodeResult> RunAsync(
        EncodeJob job,
        IProgress<EncodeProgress>? progress,
        CancellationToken cancellationToken)
    {
        EncodeResult result = await _runner.RunAsync(
                _commandBuilder.Build(job),
                job.TrimRange?.Duration ?? job.Source.Duration,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        return result.IsCancelled
            ? throw new OperationCanceledException("Video processing was cancelled.", cancellationToken)
            : result;
    }

    // FFmpeg подписывает сообщения кодировщика его именем. Испорченный исходник другой кодировщик не исправит.
    private static bool IsHardwareEncoderFailure(EncodeJob job, EncodeResult result)
    {
        return !result.IsSuccess &&
            job.Encoder is { IsHardwareAccelerated: true } encoder &&
            !IsDiskFull(result) &&
            result.StandardError.Contains($"{encoder.EncoderName} @", StringComparison.Ordinal);
    }

    private static bool IsDiskFull(EncodeResult result)
    {
        return result.StandardError.Contains("No space left on device", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<EncoderCapability> SelectEncoderAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<EncoderCapability> capabilities =
            await _encoderDetector.DetectAsync(cancellationToken).ConfigureAwait(false);

        return capabilities.FirstOrDefault(capability => capability.IsAvailable)
            ?? throw new InvalidOperationException("No supported video encoder is available.");
    }

    private static void ValidateRequest(ProcessingRequest request)
    {
        if (request.Source.Duration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "The source duration must be positive.");
        }

        if (request.Range is { } range && range.End > request.Source.Duration)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                "The trim range must be within the source duration.");
        }
    }
}

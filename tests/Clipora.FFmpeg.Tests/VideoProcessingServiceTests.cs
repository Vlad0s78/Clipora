using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.FFmpeg.Tests;

public sealed class VideoProcessingServiceTests : IDisposable
{
    private readonly string _temporaryDirectory = Path.Combine(
        Path.GetTempPath(),
        "Clipora.Tests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task ProcessAsync_Compress_SelectsFirstAvailableEncoderAndFinalizesCopy()
    {
        string sourcePath = CreateSource();
        string outputDirectory = Path.Combine(_temporaryDirectory, "output");
        EncoderCapability selectedEncoder = new("hevc_nvenc", true, true, null);
        RecordingEncoderDetector detector = new(
        [
            new EncoderCapability("av1_nvenc", false, true, "unavailable"),
            selectedEncoder,
            new EncoderCapability("libsvtav1", true, false, null),
        ]);
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = SuccessfulRunner("compressed");
        VideoProcessingService service = CreateService(detector, builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(sourcePath, TimeSpan.FromMinutes(2))) with { OutputDirectory = outputDirectory });
        string finalPath = result.OutputPath;

        Assert.Equal(Path.Combine(outputDirectory, "source_фрагмент.mp4"), finalPath);
        Assert.Equal("compressed", File.ReadAllText(finalPath));
        Assert.Equal("original", File.ReadAllText(sourcePath));
        Assert.False(File.Exists(builder.Job!.TemporaryOutputPath));
        Assert.Equal(selectedEncoder, builder.Job.Encoder);
        Assert.Null(builder.Job.TrimRange);
        Assert.Equal(TimeSpan.FromMinutes(2), runner.SourceDuration);
        Assert.Equal(1, detector.CallCount);
    }

    [Fact]
    public async Task ProcessAsync_TrimAndCompress_UsesTrimDuration()
    {
        string sourcePath = CreateSource();
        TrimRange range = new(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(37));
        RecordingEncoderDetector detector = AvailableDetector();
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = SuccessfulRunner("trimmed and compressed");
        VideoProcessingService service = CreateService(detector, builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(sourcePath, TimeSpan.FromMinutes(1)), range));
        string finalPath = result.OutputPath;

        Assert.EndsWith("source_фрагмент.mp4", finalPath, StringComparison.Ordinal);
        Assert.Equal("trimmed and compressed", File.ReadAllText(finalPath));
        Assert.Equal(range, builder.Job!.TrimRange);
        Assert.NotNull(builder.Job.Encoder);
        Assert.Equal(range.Duration, runner.SourceDuration);
        Assert.Equal(1, detector.CallCount);
    }

    [Fact]
    public async Task ProcessAsync_TrimOnly_SkipsEncoderDetectionAndUsesTrimDuration()
    {
        string sourcePath = CreateSource();
        TrimRange range = new(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(11));
        RecordingEncoderDetector detector = new([], throwWhenCalled: true);
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = SuccessfulRunner("trimmed");
        VideoProcessingService service = CreateService(detector, builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(sourcePath, TimeSpan.FromSeconds(20)), range) with { IsStreamCopy = true });
        string finalPath = result.OutputPath;

        Assert.EndsWith("source_фрагмент.mp4", finalPath, StringComparison.Ordinal);
        Assert.Equal("trimmed", File.ReadAllText(finalPath));
        Assert.Null(builder.Job!.Encoder);
        Assert.Equal(range.Duration, runner.SourceDuration);
        Assert.Equal(0, detector.CallCount);
    }

    [Fact]
    public async Task ProcessAsync_CancelledRunDeletesTemporaryOutput()
    {
        string sourcePath = CreateSource();
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                File.WriteAllText(command.TemporaryOutputPath, "partial");
                return new EncodeResult(false, true, -1, null, string.Empty, TimeSpan.Zero);
            },
        };
        VideoProcessingService service = CreateService(AvailableDetector(), builder, runner);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ProcessAsync(
                Request(TestVideos.Create(sourcePath, TimeSpan.FromSeconds(20)))));

        Assert.False(File.Exists(builder.Job!.TemporaryOutputPath));
        Assert.False(File.Exists(builder.Job.FinalOutputPath));
        Assert.Equal("original", File.ReadAllText(sourcePath));
    }

    [Fact]
    public async Task ProcessAsync_NoAvailableEncoderDoesNotBuildOrRun()
    {
        string sourcePath = CreateSource();
        RecordingEncoderDetector detector = new(
        [
            new EncoderCapability("av1_nvenc", false, true, "unavailable"),
            new EncoderCapability("libsvtav1", false, false, "unavailable"),
        ]);
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new();
        VideoProcessingService service = CreateService(detector, builder, runner);

        InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ProcessAsync(
                Request(TestVideos.Create(sourcePath, TimeSpan.FromSeconds(20)))));

        Assert.Contains("No supported video encoder", exception.Message, StringComparison.Ordinal);
        Assert.Null(builder.Job);
        Assert.Equal(0, runner.CallCount);
        Assert.Equal("original", File.ReadAllText(sourcePath));
        Assert.False(File.Exists(Path.Combine(_temporaryDirectory, "source_фрагмент.tmp.mp4")));
    }

    [Fact]
    public async Task ProcessAsync_FinalizationFailureDeletesTemporaryAndPreservesExistingFinal()
    {
        string sourcePath = CreateSource();
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                File.WriteAllText(command.TemporaryOutputPath, "new output");
                File.WriteAllText(builder.Job!.FinalOutputPath, "existing output");
                return new EncodeResult(
                    true,
                    false,
                    0,
                    command.TemporaryOutputPath,
                    string.Empty,
                    TimeSpan.FromSeconds(1));
            },
        };
        VideoProcessingService service = CreateService(AvailableDetector(), builder, runner);

        await Assert.ThrowsAsync<IOException>(
            () => service.ProcessAsync(
                Request(TestVideos.Create(sourcePath, TimeSpan.FromSeconds(20)))));

        Assert.False(File.Exists(builder.Job!.TemporaryOutputPath));
        Assert.Equal("existing output", File.ReadAllText(builder.Job.FinalOutputPath));
        Assert.Equal("original", File.ReadAllText(sourcePath));
    }

    // Сжатая копия занимает 10 байт. Решает размер настоящей копии без сжатия, а не оценка по длительности.
    [Theory]
    [InlineData(1_000, 5, false)]
    [InlineData(11, 9, true)]
    [InlineData(11, 11, false)]
    [InlineData(9, 9, true)]
    public async Task ProcessAsync_KeepsOriginalQualityWhenCompressionDoesNotHelp(
        long sourceSize,
        int copySize,
        bool keepsOriginal)
    {
        string sourcePath = CreateSource();
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                bool isCopy = builder.Job!.Mode is EncodeMode.Copy;
                File.WriteAllText(command.TemporaryOutputPath, new string(isCopy ? 'c' : 'e', isCopy ? copySize : 10));
                return new EncodeResult(true, false, 0, command.TemporaryOutputPath, string.Empty, TimeSpan.Zero);
            },
        };
        VideoProcessingService service = CreateService(AvailableDetector(), builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(sourcePath, fileSizeBytes: sourceSize)));

        Assert.EndsWith("source_фрагмент.mp4", result.OutputPath, StringComparison.Ordinal);
        Assert.Equal(keepsOriginal ? 'c' : 'e', File.ReadAllText(result.OutputPath)[0]);
        Assert.Equal(keepsOriginal ? 10L : null, result.DiscardedSizeBytes);
        Assert.Equal(keepsOriginal ? copySize : 10, result.OutputSizeBytes);
        Assert.Equal(2, Directory.GetFiles(_temporaryDirectory).Length);
    }

    [Fact]
    public async Task ProcessAsync_CopyFailure_KeepsEncodedFile()
    {
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                if (builder.Job!.Mode is EncodeMode.TrimOnly)
                {
                    return new EncodeResult(false, false, 1, null, "cannot copy", TimeSpan.Zero);
                }

                File.WriteAllText(command.TemporaryOutputPath, "encoded");
                return new EncodeResult(true, false, 0, command.TemporaryOutputPath, string.Empty, TimeSpan.Zero);
            },
        };

        VideoProcessingResult result = await CreateService(AvailableDetector(), builder, runner).ProcessAsync(
            Request(
                TestVideos.Create(CreateSource(), fileSizeBytes: 5),
                new TrimRange(TimeSpan.Zero, TimeSpan.FromSeconds(5))));

        Assert.Equal("encoded", File.ReadAllText(result.OutputPath));
        Assert.Null(result.DiscardedSizeBytes);
    }

    [Fact]
    public async Task ProcessAsync_PassesQualityAndTracksToEncoder()
    {
        RecordingCommandBuilder builder = new();
        HashSet<int> tracks = [2];

        await CreateService(AvailableDetector(), builder, SuccessfulRunner("x")).ProcessAsync(
            Request(TestVideos.Create(CreateSource())) with
            {
                Quality = QualityLevel.Original,
                AudioStreamIndexes = tracks,
            });

        Assert.Equal(QualityLevel.Original, builder.Job!.Quality);
        Assert.Same(tracks, builder.Job.AudioStreamIndexes);
    }

    [Fact]
    public async Task ProcessAsync_HardwareDecodingFailure_RetriesWithSoftwareDecoding()
    {
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                Assert.False(File.Exists(command.TemporaryOutputPath));
                File.WriteAllText(command.TemporaryOutputPath, "encoded");
                return builder.Job!.UseHardwareDecoding
                    ? new EncodeResult(false, false, 69, null, "Hardware is lacking required capabilities", TimeSpan.Zero)
                    : new EncodeResult(true, false, 0, command.TemporaryOutputPath, string.Empty, TimeSpan.Zero);
            },
        };
        VideoProcessingService service = CreateService(NvidiaDetector(), builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(CreateSource())));

        Assert.Equal(2, runner.CallCount);
        Assert.False(result.UsedHardwareDecoding);
        Assert.Equal("hevc_nvenc", result.EncoderName);
        Assert.Equal("encoded", File.ReadAllText(result.OutputPath));
    }

    // MOV не хранит AV1, поэтому запасной кодировщик пишет MP4 рядом, а не повторяет прежний путь.
    [Theory]
    [InlineData("source.mp4", "source_фрагмент.mp4")]
    [InlineData("source.mov", "source_фрагмент.mp4")]
    public async Task ProcessAsync_FailedGpuEncoderIsReplacedBySoftwareOne(string sourceName, string expectedName)
    {
        const string failure = "[hevc_nvenc @ 000001] OpenEncodeSessionEx failed: out of memory (10)";
        RecordingCommandBuilder builder = new();
        RecordingRunner runner = new()
        {
            Handler = command =>
            {
                if (builder.Job!.Encoder!.IsHardwareAccelerated)
                {
                    return new EncodeResult(false, false, 1, null, failure, TimeSpan.Zero);
                }

                File.WriteAllText(command.TemporaryOutputPath, "software");
                return new EncodeResult(true, false, 0, command.TemporaryOutputPath, string.Empty, TimeSpan.Zero);
            },
        };
        VideoProcessingService service = CreateService(NvidiaDetector(), builder, runner);

        VideoProcessingResult result = await service.ProcessAsync(
            Request(TestVideos.Create(CreateSource(sourceName))));

        Assert.Equal(3, runner.CallCount);
        Assert.Equal("libsvtav1", result.EncoderName);
        Assert.Equal(failure, result.HardwareFailure);
        Assert.Equal(expectedName, Path.GetFileName(result.OutputPath));
        Assert.Equal("software", File.ReadAllText(result.OutputPath));
        Assert.Equal(2, Directory.GetFiles(_temporaryDirectory).Length);
    }

    [Fact]
    public async Task ProcessAsync_BrokenSourceIsNotEncodedAgainInSoftware()
    {
        RecordingRunner runner = new()
        {
            Handler = static _ => new EncodeResult(
                false, false, 1, null, "Error while decoding stream #0:0: Invalid data", TimeSpan.Zero),
        };
        VideoProcessingService service = CreateService(NvidiaDetector(), new RecordingCommandBuilder(), runner);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ProcessAsync(Request(TestVideos.Create(CreateSource()))));

        Assert.Equal(2, runner.CallCount);
    }

    [Fact]
    public async Task ProcessAsync_DiskFull_IsNotRetried()
    {
        RecordingRunner runner = new()
        {
            Handler = static _ => new EncodeResult(
                false, false, 228, null, "av_interleaved_write_frame(): No space left on device", TimeSpan.Zero),
        };
        VideoProcessingService service = CreateService(NvidiaDetector(), new RecordingCommandBuilder(), runner);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.ProcessAsync(Request(TestVideos.Create(CreateSource()))));

        Assert.Equal(1, runner.CallCount);
    }

    public void Dispose()
    {
        if (Directory.Exists(_temporaryDirectory))
        {
            Directory.Delete(_temporaryDirectory, recursive: true);
        }
    }

    private static ProcessingRequest Request(VideoFileInfo source, TrimRange? range = null)
    {
        return new ProcessingRequest(source, range, IsStreamCopy: false, QualityLevel.Balanced, "_фрагмент");
    }

    private static VideoProcessingService CreateService(
        IEncoderDetector detector,
        IFFmpegCommandBuilder builder,
        IFFmpegRunner runner)
    {
        return new VideoProcessingService(detector, builder, runner, new OutputFileService());
    }

    private static RecordingEncoderDetector AvailableDetector()
    {
        return new RecordingEncoderDetector(
            [new EncoderCapability("libsvtav1", true, false, null)]);
    }

    private static RecordingEncoderDetector NvidiaDetector()
    {
        return new RecordingEncoderDetector(
            [new EncoderCapability("hevc_nvenc", true, true, null)]);
    }

    private static RecordingRunner SuccessfulRunner(string outputContents)
    {
        return new RecordingRunner
        {
            Handler = command =>
            {
                File.WriteAllText(command.TemporaryOutputPath, outputContents);
                return new EncodeResult(
                    true,
                    false,
                    0,
                    command.TemporaryOutputPath,
                    string.Empty,
                    TimeSpan.FromSeconds(1));
            },
        };
    }

    private string CreateSource(string name = "source.mp4")
    {
        Directory.CreateDirectory(_temporaryDirectory);
        string path = Path.Combine(_temporaryDirectory, name);
        File.WriteAllText(path, "original");
        return path;
    }

    private sealed class RecordingEncoderDetector : IEncoderDetector
    {
        private readonly IReadOnlyList<EncoderCapability> _capabilities;
        private readonly bool _throwWhenCalled;

        public RecordingEncoderDetector(
            IReadOnlyList<EncoderCapability> capabilities,
            bool throwWhenCalled = false)
        {
            _capabilities = capabilities;
            _throwWhenCalled = throwWhenCalled;
        }

        public int CallCount { get; private set; }

        public Task<IReadOnlyList<EncoderCapability>> DetectAsync(
            CancellationToken cancellationToken)
        {
            CallCount++;
            if (_throwWhenCalled)
            {
                throw new InvalidOperationException("Encoder detection was not expected.");
            }

            return Task.FromResult(_capabilities);
        }
    }

    private sealed class RecordingCommandBuilder : IFFmpegCommandBuilder
    {
        public EncodeJob? Job { get; private set; }

        public FfmpegCommand Build(EncodeJob job)
        {
            Job = job;
            return new FfmpegCommand(
                "ffmpeg.exe",
                [job.TemporaryOutputPath],
                job.InputPath,
                job.TemporaryOutputPath);
        }
    }

    private sealed class RecordingRunner : IFFmpegRunner
    {
        public Func<FfmpegCommand, EncodeResult>? Handler { get; init; }

        public int CallCount { get; private set; }

        public TimeSpan SourceDuration { get; private set; }

        public Task<EncodeResult> RunAsync(
            FfmpegCommand command,
            TimeSpan sourceDuration,
            IProgress<EncodeProgress>? progress,
            CancellationToken cancellationToken)
        {
            CallCount++;
            SourceDuration = sourceDuration;
            EncodeResult result = Handler?.Invoke(command)
                ?? throw new InvalidOperationException("Runner invocation was not expected.");
            return Task.FromResult(result);
        }
    }
}

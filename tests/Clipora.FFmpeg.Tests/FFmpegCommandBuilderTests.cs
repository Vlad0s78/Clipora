using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Clipora.Core.Tools;

namespace Clipora.FFmpeg.Tests;

public sealed class FFmpegCommandBuilderTests
{
    private const string FfmpegPath = @"C:\Program Files\Clipora\Tools\ffmpeg\ffmpeg.exe";

    private readonly FFmpegCommandBuilder _builder = new(new StubToolResolver());

    [Fact]
    public void Build_TrimOnly_UsesStreamCopyAndPreservesUnicodePathsAsSingleArguments()
    {
        const string inputPath = @"D:\Видео с пробелами\исходник.mp4";
        const string temporaryPath = @"D:\Видео с пробелами\исходник_trimmed.tmp.mp4";
        EncodeJob job = CreateJob(
            inputPath,
            temporaryPath,
            @"D:\Видео с пробелами\исходник_trimmed.mp4",
            EncodeMode.TrimOnly,
            "libsvtav1",
            new TrimRange(TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(10.25)));

        FfmpegCommand command = _builder.Build(job);

        Assert.Equal(FfmpegPath, command.ExecutablePath);
        Assert.Equal(inputPath, command.SourcePath);
        Assert.Equal(temporaryPath, command.TemporaryOutputPath);
        Assert.Equal(command.TemporaryOutputPath, command.Arguments[^1]);
        Assert.Equal(
            [
                "-hide_banner",
                "-progress",
                "pipe:1",
                "-nostats",
                "-n",
                "-ss",
                "2.501",
                "-i",
                inputPath,
                "-t",
                "7.75",
                "-map",
                "0",
                "-map_metadata",
                "0",
                "-map_chapters",
                "0",
                "-c",
                "copy",
                temporaryPath,
            ],
            command.Arguments);
    }

    [Fact]
    public void Build_TrimOnly_DoesNotRequireEncoder()
    {
        EncodeJob job = new(
            @"D:\video\input.mp4",
            @"D:\video\input_trimmed.tmp.mp4",
            @"D:\video\input_trimmed.mp4",
            EncodeMode.TrimOnly,
            Encoder: null,
            new TrimRange(TimeSpan.Zero, TimeSpan.FromSeconds(5)),
            TestVideos.Create(@"D:\video\input.mp4"));

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-c", "copy");
    }

    [Fact]
    public void Build_CompressWithNvenc_UsesTheSingleFixedAv1Profile()
    {
        EncodeJob job = CreateJob(
            @"D:\Видео\input.mp4",
            @"D:\Видео\input_compressed.tmp.mp4",
            @"D:\Видео\input_compressed.mp4",
            EncodeMode.Compress,
            "av1_nvenc");

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(
            command.Arguments,
            "-c:v",
            "av1_nvenc",
            "-preset",
            "p3",
            "-rc",
            "vbr",
            "-cq",
            "31",
            "-b_ref_mode",
            "middle");
        AssertOrderedSequence(command.Arguments, "-c:a", "copy");
        Assert.Equal(@"D:\Видео\input_compressed.tmp.mp4", command.Arguments[^1]);
    }

    [Fact]
    public void Build_TrimAndCompressWithHevcNvenc_UsesTheFixedProfile()
    {
        EncodeJob job = CreateJob(
            @"D:\Видео\input.mkv",
            @"D:\Видео\input_trimmed_compressed.tmp.mkv",
            @"D:\Видео\input_trimmed_compressed.mkv",
            EncodeMode.TrimAndCompress,
            "hevc_nvenc",
            new TrimRange(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8.5)));

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-ss", "3", "-i", @"D:\Видео\input.mkv", "-t", "5.5");
        AssertOrderedSequence(
            command.Arguments,
            "-c:v", "hevc_nvenc",
            "-preset", "p5",
            "-tune", "hq",
            "-rc", "vbr",
            "-cq", "26",
            "-b:v", "0",
            "-multipass", "qres",
            "-spatial-aq", "1",
            "-temporal-aq", "1",
            "-b_ref_mode", "middle");
        Assert.Equal(1, command.Arguments.Count(argument => argument == "-i"));
        Assert.DoesNotContain("-tag:v", command.Arguments);
    }

    [Fact]
    public void Build_CompressWithSoftwareAv1Fallback_UsesMeasuredProfile()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mkv",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            "libsvtav1");

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-c:v", "libsvtav1", "-preset", "8", "-crf", "31");
        AssertOrderedSequence(command.Arguments, "-c:a", "aac", "-b:a", "128k");
        AssertOrderedSequence(command.Arguments, "-map_metadata", "0", "-map_chapters", "0");
    }

    [Fact]
    public void Build_Compression_MapsOnePrimaryVideoAndSkipsAttachedPictures()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            "libsvtav1");

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-map", "0:V:0", "-map", "0:1");
        Assert.Equal(["0:V:0", "0:1"], GetMappedStreams(command));
        Assert.DoesNotContain("0:v:0", command.Arguments);
    }

    [Theory]
    [InlineData("av1_qsv", "-global_quality", "31")]
    [InlineData("av1_amf", "-qvbr_quality_level", "31")]
    public void Build_HardwareAv1FallbacksUseTheSameFixedQuality(
        string encoderName,
        string qualityOption,
        string qualityValue)
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            encoderName);

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-c:v", encoderName);
        AssertOrderedSequence(command.Arguments, qualityOption, qualityValue);
    }

    [Theory]
    [InlineData("hevc_qsv", "-preset", "medium", "-global_quality", "26")]
    [InlineData("hevc_amf", "-quality", "quality", "-qvbr_quality_level", "26")]
    public void Build_HardwareHevcFallbacksUseVendorSpecificFixedQuality(
        string encoderName,
        string presetOption,
        string presetValue,
        string qualityOption,
        string qualityValue)
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mkv",
            @"D:\video\input_compressed.tmp.mkv",
            @"D:\video\input_compressed.mkv",
            EncodeMode.Compress,
            encoderName);

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-c:v", encoderName);
        AssertOrderedSequence(command.Arguments, presetOption, presetValue);
        AssertOrderedSequence(command.Arguments, qualityOption, qualityValue);
        Assert.DoesNotContain("-tag:v", command.Arguments);
    }

    [Theory]
    [InlineData(@"D:\video\output.tmp.mp4", @"D:\video\output.mp4")]
    [InlineData(@"D:\video\output.tmp.mov", @"D:\video\output.mov")]
    public void Build_HevcMp4FamilyOutput_AddsHvc1Tag(
        string temporaryPath,
        string finalPath)
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mkv",
            temporaryPath,
            finalPath,
            EncodeMode.Compress,
            "hevc_nvenc");

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-tag:v", "hvc1");
    }

    [Fact]
    public void Build_DifferentContainer_UsesAutomaticAacFallback()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mkv",
            @"D:\video\output.tmp.mp4",
            @"D:\video\output.mp4",
            EncodeMode.Compress,
            "libsvtav1");

        FfmpegCommand command = _builder.Build(job);

        AssertOrderedSequence(command.Arguments, "-c:a", "aac", "-b:a", "128k");
    }

    [Fact]
    public void Build_RejectsSourceOverwrite()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input.mp4",
            EncodeMode.Compress,
            "libsvtav1");

        Assert.Throws<InvalidOperationException>(() => _builder.Build(job));
    }

    [Fact]
    public void Build_RejectsUnavailableEncoderForCompression()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            "hevc_nvenc",
            encoderAvailable: false);

        Assert.Throws<InvalidOperationException>(() => _builder.Build(job));
    }

    [Theory]
    [InlineData("libx264")]
    [InlineData("unsupported_encoder")]
    public void Build_RejectsEncoderOutsideAutomaticFallbackChain(string encoderName)
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            encoderName);

        Assert.Throws<NotSupportedException>(() => _builder.Build(job));
    }

    [Fact]
    public void Build_CompressSameContainer_KeepsEveryAudioTrackAndSubtitle()
    {
        const string inputPath = @"D:\Видео\запись OBS.mkv";
        EncodeJob job = CreateJob(
            inputPath,
            @"D:\Видео\запись OBS_compressed.tmp.mkv",
            @"D:\Видео\запись OBS_compressed.mkv",
            EncodeMode.Compress,
            "hevc_nvenc",
            source: TestVideos.Create(
                inputPath,
                audio: [TestVideos.Audio(1), TestVideos.Audio(2), TestVideos.Audio(3, "unknown")],
                subtitles: [TestVideos.Subtitle(4, "subrip"), TestVideos.Subtitle(5, "hdmv_pgs_subtitle")]));

        FfmpegCommand command = _builder.Build(job);

        Assert.Equal(["0:V:0", "0:1", "0:2", "0:4", "0:5"], GetMappedStreams(command));
        AssertOrderedSequence(command.Arguments, "-c:a", "copy", "-c:s", "copy");
    }

    [Theory]
    [InlineData(EncodeMode.Compress, new[] { "0:V:0", "0:2" })]
    [InlineData(EncodeMode.Copy, new[] { "0", "-0:1", "-0:3" })]
    public void Build_SelectedAudioTracks_ExcludesTheRest(EncodeMode mode, string[] expected)
    {
        const string inputPath = @"D:\Видео\запись OBS.mkv";
        EncodeJob job = CreateJob(
            inputPath,
            @"D:\Видео\результат.tmp.mkv",
            @"D:\Видео\результат.mkv",
            mode,
            "hevc_nvenc",
            source: TestVideos.Create(
                inputPath,
                audio: [TestVideos.Audio(1), TestVideos.Audio(2), TestVideos.Audio(3)])) with
        {
            AudioStreamIndexes = new HashSet<int> { 2 },
        };

        Assert.Equal(expected, GetMappedStreams(_builder.Build(job)));
    }

    [Fact]
    public void Build_Copy_KeepsWholeFileWithoutSeekingOrEncoding()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mp4",
            @"D:\video\output.tmp.mp4",
            @"D:\video\output.mp4",
            EncodeMode.Copy,
            "hevc_nvenc");

        IReadOnlyList<string> arguments = _builder.Build(job).Arguments;

        AssertOrderedSequence(arguments, "-c", "copy");
        Assert.DoesNotContain("-ss", arguments);
        Assert.DoesNotContain("-c:v", arguments);
    }

    [Theory]
    [InlineData(QualityLevel.Original, "21")]
    [InlineData(QualityLevel.Balanced, "26")]
    [InlineData(QualityLevel.Smaller, "32")]
    public void Build_QualityLevel_ChangesOnlyConstantQuality(QualityLevel quality, string expected)
    {
        EncodeJob job = CreateHardwareJob() with { Quality = quality };

        AssertOrderedSequence(_builder.Build(job).Arguments, "-rc", "vbr", "-cq", expected, "-b:v", "0");
    }

    [Fact]
    public void Build_CompressToMp4_ConvertsTextSubtitlesAndSkipsBitmapOnes()
    {
        const string inputPath = @"D:\video\input.webm";
        EncodeJob job = CreateJob(
            inputPath,
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            "hevc_nvenc",
            source: TestVideos.Create(
                inputPath,
                subtitles: [TestVideos.Subtitle(2, "dvd_subtitle"), TestVideos.Subtitle(3, "webvtt")]));

        FfmpegCommand command = _builder.Build(job);

        Assert.Equal(["0:V:0", "0:1", "0:3"], GetMappedStreams(command));
        AssertOrderedSequence(command.Arguments, "-c:s", "mov_text");
    }

    [Fact]
    public void Build_WithoutSubtitles_AddsNoSubtitleCodec()
    {
        EncodeJob job = CreateJob(
            @"D:\video\input.mkv",
            @"D:\video\output.tmp.mkv",
            @"D:\video\output.mkv",
            EncodeMode.Compress,
            "hevc_nvenc");

        Assert.DoesNotContain("-c:s", _builder.Build(job).Arguments);
    }

    [Fact]
    public void Build_HardwareDecoding_KeepsFramesOnGpuAndPrecedesInput()
    {
        FfmpegCommand command = _builder.Build(CreateHardwareJob());

        AssertOrderedSequence(
            command.Arguments,
            "-n", "-hwaccel", "cuda", "-hwaccel_output_format", "cuda", "-i", @"D:\video\input.mp4");
        Assert.DoesNotContain("-pix_fmt", command.Arguments);
    }

    [Fact]
    public void Build_HardwareDecodingOfRotatedVideo_ReturnsFramesToMemory()
    {
        FfmpegCommand command = _builder.Build(CreateHardwareJob(rotation: 90));

        AssertOrderedSequence(command.Arguments, "-hwaccel", "cuda", "-i");
    }

    [Fact]
    public void Build_UnsupportedChroma_IsConvertedInMemory()
    {
        FfmpegCommand command = _builder.Build(CreateHardwareJob(pixelFormat: "yuv422p10le"));

        AssertOrderedSequence(command.Arguments, "-hwaccel", "cuda", "-i");
        AssertOrderedSequence(command.Arguments, "-b_ref_mode", "middle", "-pix_fmt", "p010le");
    }

    private static EncodeJob CreateHardwareJob(string pixelFormat = "yuv420p", int? rotation = null)
    {
        const string inputPath = @"D:\video\input.mp4";
        return CreateJob(
            inputPath,
            @"D:\video\input_compressed.tmp.mp4",
            @"D:\video\input_compressed.mp4",
            EncodeMode.Compress,
            "hevc_nvenc",
            source: TestVideos.Create(inputPath, pixelFormat: pixelFormat, rotation: rotation),
            useHardwareDecoding: true);
    }

    private static List<string> GetMappedStreams(FfmpegCommand command)
    {
        List<string> mappedStreams = [];
        for (int index = 0; index < command.Arguments.Count - 1; index++)
        {
            if (command.Arguments[index] == "-map")
            {
                mappedStreams.Add(command.Arguments[index + 1]);
            }
        }

        return mappedStreams;
    }

    private static EncodeJob CreateJob(
        string inputPath,
        string temporaryPath,
        string finalPath,
        EncodeMode mode,
        string encoderName,
        TrimRange? trimRange = null,
        bool encoderAvailable = true,
        VideoFileInfo? source = null,
        bool useHardwareDecoding = false)
    {
        return new EncodeJob(
            inputPath,
            temporaryPath,
            finalPath,
            mode,
            new EncoderCapability(encoderName, encoderAvailable, false, null),
            trimRange,
            source ?? TestVideos.Create(inputPath),
            useHardwareDecoding);
    }

    private static void AssertOrderedSequence(
        IReadOnlyList<string> arguments,
        params string[] expected)
    {
        for (int startIndex = 0; startIndex <= arguments.Count - expected.Length; startIndex++)
        {
            if (expected.SequenceEqual(arguments.Skip(startIndex).Take(expected.Length)))
            {
                return;
            }
        }

        Assert.Fail($"Expected sequence was not found: {string.Join(" ", expected)}");
    }

    private sealed class StubToolResolver : IBundledToolResolver
    {
        public BundledToolPaths Resolve()
        {
            return new BundledToolPaths(FfmpegPath, "ffprobe.exe");
        }
    }
}

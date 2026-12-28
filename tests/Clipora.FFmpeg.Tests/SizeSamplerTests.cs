using Clipora.Core.Models;

namespace Clipora.FFmpeg.Tests;

public sealed class SizeSamplerTests
{
    private static readonly EncoderCapability Nvidia = new("hevc_nvenc", true, true, null);

    // Старый драйвер не даст открыть три сеанса сразу, а видеокарта может не справиться вовсе.
    [Fact]
    public void CreateAttempts_FallsBackFromGpuToSoftwareEncoder()
    {
        IReadOnlyList<SizeSampler.SampleAttempt> attempts = SizeSampler.CreateAttempts(
            Nvidia,
            TestVideos.Create(@"D:\Видео\ролик.mp4"));

        Assert.Equal(
            [
                new SizeSampler.SampleAttempt(Nvidia, true, true),
                new SizeSampler.SampleAttempt(Nvidia, false, true),
                new SizeSampler.SampleAttempt(Nvidia, false, false),
                new SizeSampler.SampleAttempt(EncoderDetector.SoftwareFallback, false, false),
            ],
            attempts);
    }

    [Fact]
    public void CreateAttempts_SoftwareEncoderNeverRunsInParallel()
    {
        SizeSampler.SampleAttempt attempt = Assert.Single(SizeSampler.CreateAttempts(
            EncoderDetector.SoftwareFallback,
            TestVideos.Create(@"D:\Видео\ролик.mp4")));

        Assert.False(attempt.IsParallel);
    }

    [Fact]
    public void CreateArguments_EncodesEveryQualityFromOneShortPiece()
    {
        const string path = @"D:\Видео с пробелами\ролик.mp4";

        IReadOnlyList<string> arguments = SizeSampler.CreateArguments(
            TestVideos.Create(path),
            12.5d,
            new SizeSampler.SampleAttempt(Nvidia, UsesHardwareDecoding: true, IsParallel: true),
            Enum.GetValues<QualityLevel>(),
            @"C:\Temp\замер");

        string line = string.Join(' ', arguments);
        Assert.Contains("-hwaccel cuda -hwaccel_output_format cuda -ss 12.5 -t 1.5 -i " + path, line, StringComparison.Ordinal);
        Assert.Equal(3, arguments.Count(static argument => argument == "framecrc"));
        Assert.Contains("-cq 21", line, StringComparison.Ordinal);
        Assert.Contains("-cq 26", line, StringComparison.Ordinal);
        Assert.Contains("-cq 32", line, StringComparison.Ordinal);
    }

    [Fact]
    public void ParsePacketSizes_SkipsHeader()
    {
        const string report = """
            #software: Lavf62
            #tb 0: 1/60
            0,         -2,          0,        1,    54321, 0x12345678, S=1
            0,         -1,          4,        1,     1200, 0x12345678, F=0x0
            0,          0,          2,        1,      800, 0x12345678, F=0x0
            """;

        Assert.Equal([54321, 1200, 800], SizeSampler.ParsePacketSizes(report));
    }

    // Замер начинается с опорного кадра. В длинном видео он приходится на 250 кадров, а не на каждую секунду.
    [Fact]
    public void CalculateBytesPerSecond_SpreadsKeyframeOverItsInterval()
    {
        double rate = SizeSampler.CalculateBytesPerSecond([250_000, 1_000, 1_000, 1_000], 60d);

        Assert.Equal((1_000d + 1_000d * 249d / 250d) * 60d, rate, precision: 6);
    }

    [Fact]
    public void CalculateBytesPerSecond_RejectsEmptyMeasurement()
    {
        Assert.Throws<InvalidDataException>(() => SizeSampler.CalculateBytesPerSecond([], 60d));
    }
}

using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class OutputPolicyTests
{
    [Theory]
    [InlineData("aac", true)]
    [InlineData("opus", true)]
    [InlineData("apac", false)]
    [InlineData("unknown", false)]
    [InlineData("", false)]
    public void CanKeepAudio_SkipsTracksThatCannotBeWritten(string codec, bool expected)
    {
        Assert.Equal(expected, OutputStreamPolicy.CanKeepAudio(codec));
    }

    [Theory]
    [InlineData("subrip", ".mkv", ".mkv", SubtitleHandling.Copy)]
    [InlineData("hdmv_pgs_subtitle", ".mkv", ".MKV", SubtitleHandling.Copy)]
    [InlineData("webvtt", ".webm", ".mp4", SubtitleHandling.ConvertToMovText)]
    [InlineData("dvd_subtitle", ".avi", ".mp4", SubtitleHandling.Skip)]
    [InlineData("unknown", ".mkv", ".mkv", SubtitleHandling.Skip)]
    public void ResolveSubtitle_DependsOnCodecAndContainer(
        string codec,
        string inputExtension,
        string outputExtension,
        SubtitleHandling expected)
    {
        Assert.Equal(expected, OutputStreamPolicy.ResolveSubtitle(codec, inputExtension, outputExtension));
    }

    [Theory]
    [InlineData("hevc_nvenc", true)]
    [InlineData("av1_nvenc", true)]
    [InlineData("hevc_qsv", false)]
    [InlineData("hevc_amf", false)]
    [InlineData("libsvtav1", false)]
    public void HardwareDecoding_IsLimitedToVerifiedEncoders(string encoderName, bool expected)
    {
        Assert.Equal(expected, HardwareDecodingPolicy.IsSupported(encoderName));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(0, true)]
    [InlineData(360, true)]
    [InlineData(90, false)]
    [InlineData(-90, false)]
    [InlineData(180, false)]
    public void CanKeepFramesOnGpu_RejectsRotatedVideo(int? rotation, bool expected)
    {
        VideoFileInfo source = new(
            @"C:\Видео\телефон.mp4",
            TimeSpan.FromSeconds(1),
            1,
            null,
            [],
            [],
            [],
            new Dictionary<string, string>(),
            rotation);

        Assert.Equal(expected, HardwareDecodingPolicy.CanKeepFramesOnGpu(source));
    }

    [Theory]
    [InlineData("hevc_nvenc", "yuv422p10le", "p010le")]
    [InlineData("hevc_nvenc", "yuvj422p", "yuv420p")]
    [InlineData("hevc_nvenc", "yuv444p", null)]
    [InlineData("av1_nvenc", "yuv444p", "yuv420p")]
    [InlineData("av1_nvenc", "yuv444p10le", "p010le")]
    [InlineData("hevc_nvenc", "yuv420p10le", null)]
    [InlineData("hevc_nvenc", null, null)]
    public void PixelFormat_ConvertsOnlyUnsupportedLayouts(string encoderName, string? source, string? expected)
    {
        Assert.Equal(expected, PixelFormatPolicy.ResolveConversion(encoderName, source));
    }

    [Theory]
    [InlineData(".mp4", false)]
    [InlineData(".MOV", false)]
    [InlineData(".mkv", true)]
    [InlineData(".avi", true)]
    [InlineData(".webm", true)]
    public void StartsAtKeyframe_DependsOnEditListSupport(string extension, bool expected)
    {
        Assert.Equal(expected, TrimAccuracyPolicy.StartsAtKeyframe(extension));
    }

    [Fact]
    public void GetVisibleShift_IgnoresUnknownAndImperceptibleShift()
    {
        TimeSpan start = TimeSpan.FromSeconds(1.5d);

        Assert.Equal(TimeSpan.FromSeconds(1.5d), TrimAccuracyPolicy.GetVisibleShift(start, TimeSpan.Zero));
        Assert.Equal(TimeSpan.Zero, TrimAccuracyPolicy.GetVisibleShift(start, TimeSpan.FromSeconds(1.45d)));
        Assert.Equal(TimeSpan.Zero, TrimAccuracyPolicy.GetVisibleShift(start, TimeSpan.FromSeconds(2d)));
        Assert.Equal(TimeSpan.Zero, TrimAccuracyPolicy.GetVisibleShift(start, null));
    }
}

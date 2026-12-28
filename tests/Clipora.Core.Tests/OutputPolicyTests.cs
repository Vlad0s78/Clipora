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
    [InlineData(".mov", ".mp4", "aac", true)]
    [InlineData(".mov", ".mp4", "pcm_s24le", false)]
    [InlineData(".mov", ".mov", "pcm_s24le", true)]
    [InlineData(".avi", ".mp4", "mp3", false)]
    [InlineData(".webm", ".mkv", "opus", true)]
    public void CanCopyAudio_DependsOnContainersAndCodec(string input, string output, string codec, bool expected)
    {
        Assert.Equal(expected, OutputStreamPolicy.CanCopyAudio([codec], input, output));
    }

    [Theory]
    [InlineData("hevc_nvenc", "h264", true)]
    [InlineData("hevc_nvenc", "hevc", true)]
    [InlineData("hevc_nvenc", "av1", false)]
    [InlineData("av1_nvenc", "h264", true)]
    [InlineData("av1_nvenc", "av1", true)]
    [InlineData("av1_nvenc", "av1", false, "yuv444p")]
    [InlineData("hevc_qsv", "h264", false)]
    [InlineData("hevc_amf", "h264", false)]
    [InlineData("libsvtav1", "h264", false)]
    public void HardwareDecoding_IsLimitedToVerifiedCombinations(
        string encoderName,
        string codec,
        bool expected,
        string pixelFormat = "yuv420p")
    {
        VideoStreamInfo stream = new(
            0, codec, null, 1920, 1080, 60d, null, pixelFormat, null, null, null, null, false, true, false, null);
        VideoFileInfo source = new(
            @"C:\Видео\запись.mkv",
            TimeSpan.FromSeconds(1),
            1,
            null,
            [stream],
            [],
            [],
            new Dictionary<string, string>(),
            null);

        Assert.Equal(expected, HardwareDecodingPolicy.IsSupported(encoderName, source));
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
}

public sealed class FileSizeTextTests
{
    [Theory]
    [InlineData(0L, "0,1", FileSizeUnit.Megabytes)]
    [InlineData(4_299_161L, "4,1", FileSizeUnit.Megabytes)]
    [InlineData(25_165_824L, "24", FileSizeUnit.Megabytes)]
    [InlineData(314_572_800L, "300", FileSizeUnit.Megabytes)]
    [InlineData(9_019_431_321L, "8,4", FileSizeUnit.Gigabytes)]
    public void Create_RoundsLikeTheDesign(long bytes, string number, FileSizeUnit unit)
    {
        Assert.Equal(
            new FileSizeText(number, unit),
            FileSizeText.Create(bytes, System.Globalization.CultureInfo.GetCultureInfo("ru-RU")));
    }
}

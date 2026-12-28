using Clipora.Core;
using Clipora.Core.Models;

namespace Clipora.Core.Tests;

public sealed class OutputContainerPolicyTests
{
    [Theory]
    [InlineData(".mp4")]
    [InlineData(".mkv")]
    [InlineData(".MOV")]
    public void ResolveExtension_KeepsContainersThatHoldReEncodedVideo(string extension)
    {
        Assert.Equal(extension, OutputContainerPolicy.ResolveExtension(extension, EncodeMode.Compress));
        Assert.Equal(extension, OutputContainerPolicy.ResolveExtension(extension, EncodeMode.TrimAndCompress));
    }

    [Theory]
    [InlineData(".avi")]
    [InlineData(".webm")]
    public void ResolveExtension_FallsBackToMp4WhenContainerCannotHoldReEncodedVideo(string extension)
    {
        Assert.Equal(".mp4", OutputContainerPolicy.ResolveExtension(extension, EncodeMode.Compress));
        Assert.Equal(".mp4", OutputContainerPolicy.ResolveExtension(extension, EncodeMode.TrimAndCompress));
    }

    [Theory]
    [InlineData(".avi")]
    [InlineData(".webm")]
    [InlineData(".mkv")]
    public void ResolveExtension_KeepsSourceContainerWhenStreamsAreCopied(string extension)
    {
        Assert.Equal(extension, OutputContainerPolicy.ResolveExtension(extension, EncodeMode.TrimOnly));
    }

    // У владельцев видеокарт с AV1 и у тех, кому кодирует процессор, запись в MOV невозможна.
    [Theory]
    [InlineData(".mov", "av1_nvenc", ".mp4")]
    [InlineData(".MOV", "libsvtav1", ".mp4")]
    [InlineData(".mov", "hevc_nvenc", ".mov")]
    [InlineData(".mkv", "av1_qsv", ".mkv")]
    public void ResolveExtension_DependsOnWhatTheEncoderProduces(string extension, string encoderName, string expected)
    {
        Assert.Equal(expected, OutputContainerPolicy.ResolveExtension(extension, EncodeMode.Compress, encoderName));
        Assert.Equal(extension, OutputContainerPolicy.ResolveExtension(extension, EncodeMode.Copy, encoderName));
    }
}

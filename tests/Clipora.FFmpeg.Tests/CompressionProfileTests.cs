using Clipora.Core;
using Clipora.Core.Models;

namespace Clipora.FFmpeg.Tests;

public sealed class CompressionProfileTests
{
    [Fact]
    public void EveryPreferredEncoder_GetsWorseQualityWithEachStep()
    {
        foreach (string encoderName in EncoderDetector.PreferredEncoderNames)
        {
            int original = CompressionProfile.GetQuality(encoderName, QualityLevel.Original);
            int balanced = CompressionProfile.GetQuality(encoderName, QualityLevel.Balanced);
            int smaller = CompressionProfile.GetQuality(encoderName, QualityLevel.Smaller);

            Assert.True(original < balanced && balanced < smaller, encoderName);
        }
    }

    // Значения подобраны по VMAF. Их изменение меняет обещанное качество, поэтому оно должно быть осознанным.
    [Theory]
    [InlineData("hevc_nvenc", 21, 26, 32)]
    [InlineData("libsvtav1", 24, 31, 40)]
    public void MeasuredEncoders_KeepMeasuredValues(string encoderName, int original, int balanced, int smaller)
    {
        Assert.Equal(original, CompressionProfile.GetQuality(encoderName, QualityLevel.Original));
        Assert.Equal(balanced, CompressionProfile.GetQuality(encoderName, QualityLevel.Balanced));
        Assert.Equal(smaller, CompressionProfile.GetQuality(encoderName, QualityLevel.Smaller));
    }

    [Fact]
    public void UnknownEncoder_IsRejected()
    {
        Assert.Throws<NotSupportedException>(() => CompressionProfile.GetQuality("libx264", QualityLevel.Balanced));
    }
}

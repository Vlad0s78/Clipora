using Clipora.Core.Models;

namespace Clipora.Core;

public static class CompressionProfile
{
    public const string NvidiaAv1Encoder = "av1_nvenc";

    public const string IntelAv1Encoder = "av1_qsv";

    public const string AmdAv1Encoder = "av1_amf";

    public const string NvidiaHevcEncoder = "hevc_nvenc";

    public const string IntelHevcEncoder = "hevc_qsv";

    public const string AmdHevcEncoder = "hevc_amf";

    public const string SoftwareAv1FallbackEncoder = "libsvtav1";

    public const string NvidiaAv1Preset = "p3";

    public const string IntelAv1Preset = "medium";

    public const string AmdAv1QualityPreset = "balanced";

    public const string NvidiaHevcPreset = "p5";

    public const string NvidiaHevcTune = "hq";

    public const string IntelHevcPreset = "medium";

    public const string AmdHevcQualityPreset = "quality";

    public const string SoftwareAv1FallbackPreset = "8";

    public static bool IsAv1Encoder(string encoderName)
    {
        return encoderName is NvidiaAv1Encoder or IntelAv1Encoder or AmdAv1Encoder or SoftwareAv1FallbackEncoder;
    }

    /// <summary>
    /// Returns the constant-quality value of an encoder. Lower means better quality.
    /// </summary>
    /// <remarks>
    /// hevc_nvenc and libsvtav1 were measured with VMAF on 1080p footage: Original scores about 97-99,
    /// Balanced 96-98, Smaller 93-94. The other encoders use the same steps on their own scale.
    /// </remarks>
    public static int GetQuality(string encoderName, QualityLevel level)
    {
        return encoderName switch
        {
            NvidiaHevcEncoder or IntelHevcEncoder or AmdHevcEncoder => Select(level, 21, 26, 32),
            NvidiaAv1Encoder or IntelAv1Encoder or AmdAv1Encoder => Select(level, 26, 31, 38),
            SoftwareAv1FallbackEncoder => Select(level, 24, 31, 40),
            _ => throw new NotSupportedException($"The video encoder '{encoderName}' is not supported."),
        };
    }

    private static int Select(QualityLevel level, int original, int balanced, int smaller)
    {
        return level switch
        {
            QualityLevel.Original => original,
            QualityLevel.Balanced => balanced,
            QualityLevel.Smaller => smaller,
            _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
        };
    }
}

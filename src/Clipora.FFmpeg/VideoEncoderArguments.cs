using System.Globalization;
using Clipora.Core;
using Clipora.Core.Models;

namespace Clipora.FFmpeg;

/// <summary>
/// The only place that spells out encoder options. The probe, the size estimate and the real encode share it,
/// so a successful probe and an estimate always describe the encode that follows.
/// </summary>
internal static class VideoEncoderArguments
{
    /// <summary>
    /// Tells whether an older device that rejects the preferred options may still work with the basic ones.
    /// </summary>
    public static bool HasBasicOptions(string encoderName)
    {
        return encoderName is CompressionProfile.NvidiaHevcEncoder or
            CompressionProfile.IntelHevcEncoder or
            CompressionProfile.AmdHevcEncoder;
    }

    public static IReadOnlyList<string> Create(
        string encoderName,
        QualityLevel quality,
        bool usesBasicOptions = false)
    {
        string value = CompressionProfile.GetQuality(encoderName, quality).ToString(CultureInfo.InvariantCulture);
        string[] options = usesBasicOptions && HasBasicOptions(encoderName)
            ? CreateBasicOptions(encoderName, value)
            : CreatePreferredOptions(encoderName, value);
        return ["-c:v", encoderName, .. options];
    }

    // Старым видеокартам не хватает опорных B-кадров, временного AQ или режима QVBR. Без них сжатие чуть слабее,
    // но всё равно намного быстрее, чем на процессоре.
    private static string[] CreateBasicOptions(string encoderName, string value)
    {
        return encoderName switch
        {
            CompressionProfile.NvidiaHevcEncoder =>
            [
                "-preset", CompressionProfile.NvidiaHevcPreset,
                "-rc", "vbr",
                "-cq", value,
                "-b:v", "0",
            ],
            CompressionProfile.IntelHevcEncoder =>
            [
                "-preset", CompressionProfile.IntelHevcPreset,
                "-q:v", value,
            ],
            _ =>
            [
                "-quality", CompressionProfile.AmdHevcQualityPreset,
                "-rc", "cqp",
                "-qp_i", value,
                "-qp_p", value,
            ],
        };
    }

    private static string[] CreatePreferredOptions(string encoderName, string value)
    {
        return encoderName switch
        {
            CompressionProfile.NvidiaAv1Encoder =>
            [
                "-preset", CompressionProfile.NvidiaAv1Preset,
                "-rc", "vbr",
                "-cq", value,
                "-b_ref_mode", "middle",
            ],
            CompressionProfile.IntelAv1Encoder =>
            [
                "-preset", CompressionProfile.IntelAv1Preset,
                "-global_quality", value,
            ],
            CompressionProfile.AmdAv1Encoder =>
            [
                "-quality", CompressionProfile.AmdAv1QualityPreset,
                "-rc", "qvbr",
                "-qvbr_quality_level", value,
            ],
            CompressionProfile.NvidiaHevcEncoder =>
            [
                "-preset", CompressionProfile.NvidiaHevcPreset,
                "-tune", CompressionProfile.NvidiaHevcTune,
                "-rc", "vbr",
                "-cq", value,
                "-b:v", "0",
                "-multipass", "qres",
                "-spatial-aq", "1",
                "-temporal-aq", "1",
                "-b_ref_mode", "middle",
            ],
            CompressionProfile.IntelHevcEncoder =>
            [
                "-preset", CompressionProfile.IntelHevcPreset,
                "-global_quality", value,
            ],
            CompressionProfile.AmdHevcEncoder =>
            [
                "-quality", CompressionProfile.AmdHevcQualityPreset,
                "-rc", "qvbr",
                "-qvbr_quality_level", value,
            ],
            CompressionProfile.SoftwareAv1FallbackEncoder =>
            [
                "-preset", CompressionProfile.SoftwareAv1FallbackPreset,
                "-crf", value,
            ],
            _ => throw new NotSupportedException($"The video encoder '{encoderName}' is not supported."),
        };
    }

    /// <summary>
    /// Decoding options that must precede the input.
    /// </summary>
    public static IReadOnlyList<string> CreateHardwareDecoding(VideoFileInfo source, string? pixelFormat)
    {
        return pixelFormat is null && HardwareDecodingPolicy.CanKeepFramesOnGpu(source)
            ? ["-hwaccel", "cuda", "-hwaccel_output_format", "cuda"]
            : ["-hwaccel", "cuda"];
    }
}

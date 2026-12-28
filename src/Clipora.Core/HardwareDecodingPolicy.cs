using Clipora.Core.Models;

namespace Clipora.Core;

/// <summary>
/// Decides when the source may be decoded by the GPU that also encodes the result.
/// </summary>
public static class HardwareDecodingPolicy
{
    // Включено только для проверенной связки NVDEC и NVENC. Intel и AMD декодируют на процессоре, как раньше.
    public static bool IsSupported(string encoderName)
    {
        return encoderName is CompressionProfile.NvidiaAv1Encoder or CompressionProfile.NvidiaHevcEncoder;
    }

    // FFmpeg поворачивает кадр программным фильтром: если оставить кадры в видеопамяти, поворот потеряется.
    public static bool CanKeepFramesOnGpu(VideoFileInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int rotation = source.PrimaryVideoStream?.RotationDegrees ?? source.RotationDegrees ?? 0;
        return rotation % 360 == 0;
    }
}

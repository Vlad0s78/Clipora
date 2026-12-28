using Clipora.Core.Models;

namespace Clipora.Core;

/// <summary>
/// Decides when the source may be decoded by the GPU that also encodes the result.
/// </summary>
public static class HardwareDecodingPolicy
{
    // Включено только для проверенной связки NVDEC и NVENC. Intel и AMD декодируют на процессоре, как раньше.
    public static bool IsSupported(string encoderName, VideoFileInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return encoderName switch
        {
            // Карта, которая кодирует в AV1, умеет его и декодировать.
            CompressionProfile.NvidiaAv1Encoder => !IsAv1(source) || HasCommonAv1Format(source),
            CompressionProfile.NvidiaHevcEncoder => !IsAv1(source),
            _ => false,
        };
    }

    // FFmpeg поворачивает кадр программным фильтром: если оставить кадры в видеопамяти, поворот потеряется.
    public static bool CanKeepFramesOnGpu(VideoFileInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int rotation = source.PrimaryVideoStream?.RotationDegrees ?? source.RotationDegrees ?? 0;
        return rotation % 360 == 0;
    }

    // Остальные форматы FFmpeg при отказе видеокарты сам декодирует на процессоре. С AV1 он так не умеет:
    // читает файл до конца с ошибкой на каждом кадре, и сохранение длинной записи выглядит зависшим.
    private static bool IsAv1(VideoFileInfo source)
    {
        return string.Equals(source.PrimaryVideoStream?.Codec, "av1", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasCommonAv1Format(VideoFileInfo source)
    {
        return source.PrimaryVideoStream?.PixelFormat is "yuv420p" or "yuv420p10le";
    }
}

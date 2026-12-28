namespace Clipora.Core;

/// <summary>
/// Picks an explicit pixel format when the encoder cannot accept the chroma layout of the source.
/// </summary>
public static class PixelFormatPolicy
{
    private const string EightBitFormat = "yuv420p";
    private const string TenBitFormat = "p010le";

    /// <summary>
    /// Returns the format to convert to, or <c>null</c> when FFmpeg may pass the source format through.
    /// </summary>
    public static string? ResolveConversion(string encoderName, string? sourcePixelFormat)
    {
        ArgumentNullException.ThrowIfNull(encoderName);
        if (string.IsNullOrWhiteSpace(sourcePixelFormat))
        {
            return null;
        }

        // 4:2:2 кодируют только новейшие видеокарты, а AV1 в NVENC не принимает и 4:4:4.
        bool isUnsupported = sourcePixelFormat.Contains("422", StringComparison.Ordinal) ||
            encoderName == CompressionProfile.NvidiaAv1Encoder &&
            sourcePixelFormat.Contains("444", StringComparison.Ordinal);
        if (!isUnsupported)
        {
            return null;
        }

        bool isHighBitDepth = sourcePixelFormat.Contains("p10", StringComparison.Ordinal) ||
            sourcePixelFormat.Contains("p12", StringComparison.Ordinal) ||
            sourcePixelFormat.Contains("p16", StringComparison.Ordinal);
        return isHighBitDepth ? TenBitFormat : EightBitFormat;
    }
}

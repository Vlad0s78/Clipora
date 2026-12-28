using Clipora.Core.Models;

namespace Clipora.Core;

/// <summary>
/// Chooses the container of the produced file. Re-encoded video uses HEVC or AV1,
/// which AVI and WebM cannot legally hold and MOV holds only as HEVC, so such inputs are written as MP4.
/// </summary>
public static class OutputContainerPolicy
{
    public const string DefaultExtension = ".mp4";

    private static readonly HashSet<string> ReEncodeCapableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4",
        ".mkv",
        ".mov",
    };

    public static string ResolveExtension(string sourceExtension, EncodeMode mode, string? encoderName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceExtension);

        // Копирование потоков сохраняет исходный контейнер: перекодирования нет.
        if (mode is EncodeMode.TrimOnly or EncodeMode.Copy)
        {
            return sourceExtension;
        }

        // AV1 в MOV не записывается: такой контейнер годится только видеокартам, которые кодируют в HEVC.
        if (sourceExtension.Equals(".mov", StringComparison.OrdinalIgnoreCase) &&
            encoderName is not null &&
            CompressionProfile.IsAv1Encoder(encoderName))
        {
            return DefaultExtension;
        }

        return ReEncodeCapableExtensions.Contains(sourceExtension)
            ? sourceExtension
            : DefaultExtension;
    }
}

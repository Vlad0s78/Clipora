using Clipora.Core.Models;

namespace Clipora.Core;

/// <summary>
/// Decides which audio and subtitle tracks survive re-encoding and how.
/// </summary>
public static class OutputStreamPolicy
{
    // Для этих кодеков FFmpeg не знает способа записи в контейнер: дорожка сорвала бы всю операцию.
    private static readonly HashSet<string> UnsupportedAudioCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "unknown",
        "none",
        "apac",
    };

    private static readonly HashSet<string> TextSubtitleCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "subrip",
        "srt",
        "ass",
        "ssa",
        "webvtt",
        "text",
        "mov_text",
    };

    public static bool CanKeepAudio(string codec)
    {
        return !string.IsNullOrWhiteSpace(codec) && !UnsupportedAudioCodecs.Contains(codec);
    }

    public static SubtitleHandling ResolveSubtitle(string codec, string inputExtension, string outputExtension)
    {
        ArgumentNullException.ThrowIfNull(inputExtension);
        ArgumentNullException.ThrowIfNull(outputExtension);

        if (string.IsNullOrWhiteSpace(codec) || codec is "unknown" or "none")
        {
            return SubtitleHandling.Skip;
        }

        if (inputExtension.Equals(outputExtension, StringComparison.OrdinalIgnoreCase))
        {
            return SubtitleHandling.Copy;
        }

        // Контейнер меняется только на MP4, а он хранит лишь текстовые субтитры.
        return TextSubtitleCodecs.Contains(codec)
            ? SubtitleHandling.ConvertToMovText
            : SubtitleHandling.Skip;
    }
}

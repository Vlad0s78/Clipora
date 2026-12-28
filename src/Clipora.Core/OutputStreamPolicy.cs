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

    private static readonly HashSet<string> Mp4AudioCodecs = new(StringComparer.OrdinalIgnoreCase)
    {
        "aac",
        "ac3",
        "eac3",
        "alac",
        "mp3",
    };

    /// <summary>
    /// Tells whether the audio of a file may be copied when its container changes.
    /// </summary>
    public static bool CanCopyAudio(IEnumerable<string> codecs, string inputExtension, string outputExtension)
    {
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(inputExtension);
        ArgumentNullException.ThrowIfNull(outputExtension);

        // MOV и MP4 устроены одинаково, но несжатый звук из MOV в MP4 играют не все программы.
        return outputExtension.Equals(".mkv", StringComparison.OrdinalIgnoreCase) ||
            inputExtension.Equals(outputExtension, StringComparison.OrdinalIgnoreCase) ||
            inputExtension.Equals(".mov", StringComparison.OrdinalIgnoreCase) && codecs.All(Mp4AudioCodecs.Contains);
    }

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

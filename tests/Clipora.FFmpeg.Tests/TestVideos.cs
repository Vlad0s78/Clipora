using Clipora.Core.Models;

namespace Clipora.FFmpeg.Tests;

internal static class TestVideos
{
    public static VideoFileInfo Create(
        string path,
        TimeSpan? duration = null,
        long fileSizeBytes = 1_000,
        IReadOnlyList<AudioStreamInfo>? audio = null,
        IReadOnlyList<SubtitleStreamInfo>? subtitles = null,
        string pixelFormat = "yuv420p",
        int? rotation = null)
    {
        VideoStreamInfo video = new(
            0, "h264", "High", 1920, 1080, 60d, null, pixelFormat, null, null, null, null,
            IsHdr: false, IsDefault: true, IsAttachedPicture: false, rotation);
        return new VideoFileInfo(
            path,
            duration ?? TimeSpan.FromMinutes(1),
            fileSizeBytes,
            null,
            [video],
            audio ?? [Audio(1)],
            subtitles ?? [],
            new Dictionary<string, string>(),
            rotation);
    }

    public static AudioStreamInfo Audio(int index, string codec = "aac")
    {
        return new AudioStreamInfo(index, codec, null, 2, 48_000, null, IsDefault: index == 1);
    }

    public static SubtitleStreamInfo Subtitle(int index, string codec)
    {
        return new SubtitleStreamInfo(index, codec, null, IsDefault: false, IsForced: false);
    }
}

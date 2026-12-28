namespace Clipora.App.ViewModels;

internal static class CodecNames
{
    public static string Format(string codec)
    {
        return codec.ToLowerInvariant() switch
        {
            "h264" => "H.264",
            "h265" or "hevc" => "HEVC",
            "opus" => "Opus",
            "vorbis" => "Vorbis",
            "prores" => "ProRes",
            "mpeg4" => "MPEG-4",
            "mjpeg" => "MJPEG",
            string value when value.StartsWith("pcm_", StringComparison.Ordinal) => "PCM",
            string value => value.ToUpperInvariant(),
        };
    }
}

namespace Clipora.Core;

public static class VideoFileSupport
{
    public static IReadOnlyList<string> Extensions { get; } = [".mp4", ".mkv", ".mov", ".avi", ".webm"];

    public static bool IsSupportedPath(string? path)
    {
        return !string.IsNullOrWhiteSpace(path)
            && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }
}

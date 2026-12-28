using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface IFFprobeService
{
    Task<VideoFileInfo> AnalyzeAsync(string inputPath, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the keyframe a stream copy would start from, or <c>null</c> when it cannot be determined.
    /// </summary>
    Task<TimeSpan?> FindKeyframeBeforeAsync(
        string inputPath,
        TimeSpan position,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads every keyframe of the main video stream. Takes as long as reading the file from disk.
    /// </summary>
    Task<KeyframeIndex> ReadKeyframesAsync(string inputPath, CancellationToken cancellationToken);
}

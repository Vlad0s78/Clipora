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
}

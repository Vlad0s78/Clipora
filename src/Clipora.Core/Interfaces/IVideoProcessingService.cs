using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface IVideoProcessingService
{
    Task<VideoProcessingResult> ProcessAsync(
        VideoFileInfo source,
        EncodeMode mode,
        TrimRange? trimRange = null,
        string? outputDirectory = null,
        IProgress<EncodeProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

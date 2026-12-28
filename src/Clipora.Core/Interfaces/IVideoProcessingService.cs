using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface IVideoProcessingService
{
    Task<VideoProcessingResult> ProcessAsync(
        ProcessingRequest request,
        IProgress<EncodeProgress>? progress = null,
        CancellationToken cancellationToken = default);
}

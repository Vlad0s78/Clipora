using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface ISizeSampler
{
    /// <summary>
    /// Encodes a short piece with every quality step and reports how many bytes per second each one needs.
    /// </summary>
    Task<SizeSample> MeasureAsync(
        VideoFileInfo source,
        double positionSeconds,
        CancellationToken cancellationToken);
}

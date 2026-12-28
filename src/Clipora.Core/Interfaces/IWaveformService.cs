using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface IWaveformService
{
    /// <summary>
    /// Reads the loudness of an audio stream. Partial results are reported while the file is being read.
    /// </summary>
    Task<WaveformPeaks> ReadAsync(
        string videoPath,
        int audioStreamIndex,
        IProgress<WaveformPeaks>? progress,
        CancellationToken cancellationToken);
}

namespace Clipora.Core.Interfaces;

public sealed record StripFrame(double Seconds, string ImagePath);

public interface IFrameStripService
{
    /// <summary>
    /// Extracts frames at the requested moments and reports each one as soon as it is ready.
    /// Frames that have been extracted before come from the cache.
    /// </summary>
    Task LoadAsync(
        string videoPath,
        IReadOnlyList<double> positions,
        IProgress<StripFrame> progress,
        CancellationToken cancellationToken);
}

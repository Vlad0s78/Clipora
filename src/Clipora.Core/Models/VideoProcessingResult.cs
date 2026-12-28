namespace Clipora.Core.Models;

/// <summary>
/// Outcome of a finished operation. <see cref="DiscardedSizeBytes"/> is set when the encoded copy turned out
/// larger than the original fragment, so the fragment was saved without re-encoding instead.
/// <see cref="HardwareFailure"/> explains why the GPU encoder was replaced by the software one.
/// </summary>
public sealed record VideoProcessingResult(
    string OutputPath,
    long OutputSizeBytes,
    string? EncoderName,
    bool UsedHardwareDecoding,
    long? DiscardedSizeBytes = null,
    string? HardwareFailure = null);

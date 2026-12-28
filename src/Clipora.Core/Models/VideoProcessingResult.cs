namespace Clipora.Core.Models;

/// <summary>
/// Outcome of a finished operation. <see cref="OutputPath"/> is <c>null</c> when the compressed copy
/// was not smaller than the source and therefore was discarded.
/// </summary>
public sealed record VideoProcessingResult(
    string? OutputPath,
    long OutputSizeBytes,
    string? EncoderName,
    bool UsedHardwareDecoding);

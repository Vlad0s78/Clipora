namespace Clipora.Core.Models;

/// <param name="AudioStreamIndexes">Audio streams to keep, or <c>null</c> to keep all of them.</param>
public sealed record EncodeJob(
    string InputPath,
    string TemporaryOutputPath,
    string FinalOutputPath,
    EncodeMode Mode,
    EncoderCapability? Encoder,
    TrimRange? TrimRange,
    VideoFileInfo Source,
    bool UseHardwareDecoding = false,
    QualityLevel Quality = QualityLevel.Balanced,
    IReadOnlySet<int>? AudioStreamIndexes = null);

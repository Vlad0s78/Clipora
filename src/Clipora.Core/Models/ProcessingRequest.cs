namespace Clipora.Core.Models;

/// <param name="Range">Fragment to save, or <c>null</c> for the whole file.</param>
/// <param name="IsStreamCopy">Keeps the original streams. The range must start at a keyframe.</param>
/// <param name="FileNameSuffix">Localized ending of the output name, for example "_fragment".</param>
/// <param name="AudioStreamIndexes">Audio streams to keep, or <c>null</c> to keep all of them.</param>
public sealed record ProcessingRequest(
    VideoFileInfo Source,
    TrimRange? Range,
    bool IsStreamCopy,
    QualityLevel Quality,
    string FileNameSuffix,
    string? OutputDirectory = null,
    IReadOnlySet<int>? AudioStreamIndexes = null);

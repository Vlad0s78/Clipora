namespace Clipora.Core.Models;

/// <param name="UsesBasicOptions">The device rejected the preferred options but works with the basic ones.</param>
public sealed record EncoderCapability(
    string EncoderName,
    bool IsAvailable,
    bool IsHardwareAccelerated,
    string? Diagnostic,
    bool UsesBasicOptions = false);

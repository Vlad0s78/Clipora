namespace Clipora.Core.Models;

public enum EncodeMode
{
    TrimOnly,
    Compress,
    TrimAndCompress,

    /// <summary>
    /// The whole file without re-encoding.
    /// </summary>
    Copy,
}

namespace Clipora.Core;

public enum FailureReason
{
    Unknown,
    SourceMissing,
    SourceUnreadable,
    UnsupportedFormat,
    RecordingInterrupted,
    NoVideoStream,
    AccessDenied,
    NoSpace,
    OutputFolderMissing,
    EncoderUnavailable,
}

/// <summary>
/// Turns FFmpeg diagnostics and system errors into reasons that can be explained to a person.
/// </summary>
public static class FailureClassifier
{
    private const int DiskFullHResult = unchecked((int)0x80070070);
    private const int HandleDiskFullHResult = unchecked((int)0x80070027);

    public static FailureReason Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            FailureReason reason = current switch
            {
                FileNotFoundException => FailureReason.SourceMissing,
                DirectoryNotFoundException => FailureReason.OutputFolderMissing,
                UnauthorizedAccessException => FailureReason.AccessDenied,
                IOException { HResult: DiskFullHResult or HandleDiskFullHResult } => FailureReason.NoSpace,
                _ => ClassifyDiagnostic(current.Message),
            };
            if (reason is not FailureReason.Unknown)
            {
                return reason;
            }
        }

        return FailureReason.Unknown;
    }

    public static FailureReason ClassifyDiagnostic(string? diagnostic)
    {
        if (string.IsNullOrWhiteSpace(diagnostic))
        {
            return FailureReason.Unknown;
        }

        (string Marker, FailureReason Reason)[] markers =
        [
            ("No space left on device", FailureReason.NoSpace),
            ("moov atom not found", FailureReason.RecordingInterrupted),
            ("does not contain a video stream", FailureReason.NoVideoStream),
            ("No supported video encoder", FailureReason.EncoderUnavailable),
            ("Permission denied", FailureReason.AccessDenied),
            ("Invalid data found when processing input", FailureReason.SourceUnreadable),
            ("does not contain a valid duration", FailureReason.SourceUnreadable),
        ];
        foreach ((string marker, FailureReason reason) in markers)
        {
            if (diagnostic.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return reason;
            }
        }

        return FailureReason.Unknown;
    }
}

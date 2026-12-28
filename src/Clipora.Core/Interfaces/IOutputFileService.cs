using Clipora.Core.Models;

namespace Clipora.Core.Interfaces;

public interface IOutputFileService
{
    OutputFilePlan CreatePlan(
        string sourcePath,
        EncodeMode mode,
        string suffix,
        string? outputDirectory = null,
        string? encoderName = null);

    /// <summary>
    /// Plans a second version of the same result while the temporary file of the first one still exists.
    /// </summary>
    OutputFilePlan CreateAlternativePlan(OutputFilePlan plan, EncodeMode mode, string suffix);

    long GetTemporaryFileSize(OutputFilePlan plan);

    Task FinalizeAsync(OutputFilePlan plan, CancellationToken cancellationToken);

    void DeleteTemporaryFile(OutputFilePlan plan);
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Clipora.FFmpeg;

namespace Clipora.Media;

/// <summary>
/// Runs FFmpeg for background media reading: hidden, tied to the application and slower than the preview.
/// </summary>
internal static class MediaProcess
{
    private const int MaximumDiagnosticLength = 2048;

    public static ProcessStartInfo CreateStartInfo(string ffmpegPath, IEnumerable<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ProcessStartInfo startInfo = new()
        {
            FileName = ffmpegPath,
            WorkingDirectory = Path.GetDirectoryName(ffmpegPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    /// <summary>
    /// Returns the exit code and diagnostics after <paramref name="readOutput"/> has consumed the output stream.
    /// </summary>
    public static async Task<(int ExitCode, string Diagnostic)> RunAsync(
        ProcessStartInfo startInfo,
        Func<Stream, Task> readOutput,
        CancellationToken cancellationToken)
    {
        using Process process = new() { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Unable to start FFmpeg at '{startInfo.FileName}'.",
                exception);
        }

        ChildProcessJob.Shared.Attach(process);
        LowerPriority(process);

        // Завершение процесса закрывает потоки, поэтому чтение ниже не зависнет и после отмены.
        await using CancellationTokenRegistration registration = cancellationToken.Register(
            static state => ProcessTermination.TryKill((Process)state!),
            process);
        Task<string> diagnosticTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await readOutput(process.StandardOutput.BaseStream).ConfigureAwait(false);
        string diagnostic = await diagnosticTask.ConfigureAwait(false);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return (process.ExitCode, diagnostic.Length <= MaximumDiagnosticLength
            ? diagnostic.Trim()
            : diagnostic[^MaximumDiagnosticLength..].Trim());
    }

    private static void LowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
        }
    }
}

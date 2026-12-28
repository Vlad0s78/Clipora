using System.Diagnostics;

namespace Clipora.FFmpeg.Tests;

public sealed class ChildProcessJobTests : IDisposable
{
    private readonly string _temporaryDirectory = Path.Combine(
        Path.GetTempPath(),
        "Clipora.Job.Tests",
        "Видео с пробелами",
        Guid.NewGuid().ToString("N"));

    // Освобождение задания соответствует гибели приложения: Windows закрывает его дескрипторы.
    [Fact]
    public async Task ClosingJob_TerminatesAttachedProcess()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(_temporaryDirectory);
        ProcessStartInfo startInfo = new(Path.Combine(AppContext.BaseDirectory, "Clipora.FFmpeg.TestHost.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
        };
        startInfo.ArgumentList.Add("unresponsive");
        startInfo.ArgumentList.Add(Path.Combine(_temporaryDirectory, "started"));
        startInfo.ArgumentList.Add("q");
        startInfo.ArgumentList.Add("source");
        startInfo.ArgumentList.Add("output");
        using Process process = Process.Start(startInfo)!;

        try
        {
            ChildProcessJob job = new();
            Assert.True(job.Attach(process));
            Assert.False(process.HasExited);

            job.Dispose();

            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(process.HasExited);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_temporaryDirectory))
        {
            Directory.Delete(_temporaryDirectory, recursive: true);
        }
    }
}

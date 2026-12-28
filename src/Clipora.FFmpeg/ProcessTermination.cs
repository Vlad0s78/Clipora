using System.ComponentModel;
using System.Diagnostics;

namespace Clipora.FFmpeg;

public static class ProcessTermination
{
    public static void TryKill(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or NotSupportedException or Win32Exception)
        {
        }
    }
}

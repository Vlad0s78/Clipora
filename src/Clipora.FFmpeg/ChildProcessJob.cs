using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Clipora.FFmpeg;

/// <summary>
/// Ties FFmpeg processes to the lifetime of this process through a Windows job object, so that
/// a crash or a forced exit of the application never leaves an encoder running in the background.
/// </summary>
public sealed class ChildProcessJob : IDisposable
{
    private const int ExtendedLimitInformationClass = 9;
    private const uint KillOnJobClose = 0x00002000;

    private readonly SafeFileHandle? _handle;

    internal ChildProcessJob()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        SafeFileHandle handle = CreateJobObject(0, null);
        ExtendedLimitInformation information = new()
        {
            BasicLimitInformation = new BasicLimitInformation { LimitFlags = KillOnJobClose },
        };
        if (handle.IsInvalid ||
            !SetInformationJobObject(
                handle,
                ExtendedLimitInformationClass,
                ref information,
                (uint)Marshal.SizeOf<ExtendedLimitInformation>()))
        {
            handle.Dispose();
            return;
        }

        _handle = handle;
    }

    // Дескриптор намеренно не освобождается: Windows закроет его вместе с процессом и завершит FFmpeg.
    public static ChildProcessJob Shared { get; } = new();

    /// <summary>
    /// Attaches a started process. Failure is not an error: the process simply keeps its own lifetime.
    /// </summary>
    public bool Attach(Process process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (_handle is null)
        {
            return false;
        }

        try
        {
            return AssignProcessToJobObject(_handle, process.SafeHandle);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        _handle?.Dispose();
    }

    [DllImport("Kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObject(nint securityAttributes, string? name);

    [DllImport("Kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(
        SafeFileHandle job,
        int informationClass,
        ref ExtendedLimitInformation information,
        uint informationLength);

    [DllImport("Kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public BasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }
}

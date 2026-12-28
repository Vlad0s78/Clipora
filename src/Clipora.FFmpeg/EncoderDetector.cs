using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;

namespace Clipora.FFmpeg;

public sealed class EncoderDetector : IEncoderDetector
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TerminationTimeout = TimeSpan.FromSeconds(2);

    internal static readonly IReadOnlyList<string> PreferredEncoderNames =
    [
        CompressionProfile.NvidiaAv1Encoder,
        CompressionProfile.IntelAv1Encoder,
        CompressionProfile.AmdAv1Encoder,
        CompressionProfile.NvidiaHevcEncoder,
        CompressionProfile.IntelHevcEncoder,
        CompressionProfile.AmdHevcEncoder,
        CompressionProfile.SoftwareAv1FallbackEncoder
    ];

    /// <summary>
    /// The bundled software encoder. It needs no GPU, so it can finish a job that the GPU could not.
    /// </summary>
    internal static readonly EncoderCapability SoftwareFallback = new(
        CompressionProfile.SoftwareAv1FallbackEncoder,
        IsAvailable: true,
        IsHardwareAccelerated: false,
        Diagnostic: null);

    private readonly IBundledToolResolver _toolResolver;
    private readonly Func<string, string, bool, CancellationToken, Task<EncoderCapability>> _probe;
    private readonly SemaphoreSlim _detectionLock = new(1, 1);
    private IReadOnlyList<EncoderCapability>? _detectedCapabilities;

    public EncoderDetector(IBundledToolResolver toolResolver)
        : this(toolResolver, ProbeAsync)
    {
    }

    internal EncoderDetector(
        IBundledToolResolver toolResolver,
        Func<string, string, bool, CancellationToken, Task<EncoderCapability>> probe)
    {
        _toolResolver = toolResolver ?? throw new ArgumentNullException(nameof(toolResolver));
        _probe = probe;
    }

    public async Task<IReadOnlyList<EncoderCapability>> DetectAsync(
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<EncoderCapability>? cachedCapabilities = Volatile.Read(ref _detectedCapabilities);
        if (cachedCapabilities is not null)
        {
            return cachedCapabilities;
        }

        await _detectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            cachedCapabilities = Volatile.Read(ref _detectedCapabilities);
            if (cachedCapabilities is not null)
            {
                return cachedCapabilities;
            }

            string ffmpegPath = _toolResolver.Resolve().FfmpegPath;
            List<EncoderCapability> capabilities = new(PreferredEncoderNames.Count);

            foreach (string encoderName in PreferredEncoderNames)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EncoderCapability capability = await _probe(ffmpegPath, encoderName, false, cancellationToken)
                    .ConfigureAwait(false);
                if (!capability.IsAvailable && VideoEncoderArguments.HasBasicOptions(encoderName))
                {
                    EncoderCapability basic = await _probe(ffmpegPath, encoderName, true, cancellationToken)
                        .ConfigureAwait(false);

                    // Причина первого отказа важнее: по ней видно, чего не хватило видеокарте.
                    capability = basic.IsAvailable
                        ? basic with { UsesBasicOptions = true, Diagnostic = capability.Diagnostic }
                        : capability;
                }

                capabilities.Add(capability);

                // Профиль всегда берёт первый доступный кодировщик, поэтому остальные пробы не нужны.
                if (capability.IsAvailable)
                {
                    break;
                }
            }

            IReadOnlyList<EncoderCapability> result = capabilities.AsReadOnly();

            // Пустой результат не кэшируется: недоступность может быть временной (драйвер, обновление FFmpeg).
            if (capabilities.Exists(static capability => capability.IsAvailable))
            {
                Volatile.Write(ref _detectedCapabilities, result);
            }

            return result;
        }
        finally
        {
            _detectionLock.Release();
        }
    }

    internal static ProcessStartInfo CreateStartInfo(
        string ffmpegPath,
        string encoderName,
        bool usesBasicOptions = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ffmpegPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(encoderName);

        ProcessStartInfo startInfo = new()
        {
            FileName = ffmpegPath,
            WorkingDirectory = Path.GetDirectoryName(ffmpegPath) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        AddArguments(
            startInfo,
            "-hide_banner",
            "-v", "error",
            "-f", "lavfi",
            "-i", "color=c=black:s=640x360:r=24:d=0.25",
            "-frames:v", "1",
            "-an",
            "-sn",
            "-dn");
        AddArguments(startInfo, [.. VideoEncoderArguments.Create(encoderName, QualityLevel.Balanced, usesBasicOptions)]);
        AddArguments(startInfo, "-f", "null", "-");
        return startInfo;
    }

    private static async Task<EncoderCapability> ProbeAsync(
        string ffmpegPath,
        string encoderName,
        bool usesBasicOptions,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo startInfo = CreateStartInfo(ffmpegPath, encoderName, usesBasicOptions);
        using Process process = new() { StartInfo = startInfo };

        try
        {
            if (!process.Start())
            {
                return Unavailable(encoderName, "FFmpeg process did not start.");
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            return Unavailable(encoderName, exception.Message);
        }

        ChildProcessJob.Shared.Attach(process);

        Task<string> standardOutputTask = process.StandardOutput.ReadToEndAsync();
        Task<string> standardErrorTask = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(ProbeTimeout);
        using CancellationTokenSource combined = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);

        try
        {
            await process.WaitForExitAsync(combined.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (combined.IsCancellationRequested)
        {
            TryTerminate(process);
            await DrainBoundedAsync(process, standardOutputTask, standardErrorTask).ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();
            return Unavailable(encoderName, "Real encode probe timed out.");
        }

        await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);
        string diagnostic = FormatDiagnostic(standardErrorTask.Result);

        return new EncoderCapability(
            encoderName,
            process.ExitCode == 0,
            IsHardwareEncoder(encoderName),
            process.ExitCode == 0 ? null : diagnostic);
    }

    private static EncoderCapability Unavailable(string encoderName, string diagnostic)
    {
        return new EncoderCapability(
            encoderName,
            IsAvailable: false,
            IsHardwareAccelerated: IsHardwareEncoder(encoderName),
            FormatDiagnostic(diagnostic));
    }

    private static bool IsHardwareEncoder(string encoderName)
    {
        return encoderName is CompressionProfile.NvidiaAv1Encoder or
            CompressionProfile.IntelAv1Encoder or CompressionProfile.AmdAv1Encoder or
            CompressionProfile.NvidiaHevcEncoder or CompressionProfile.IntelHevcEncoder or
            CompressionProfile.AmdHevcEncoder;
    }

    private static void AddArguments(ProcessStartInfo startInfo, params string[] arguments)
    {
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }
    }

    private static void TryTerminate(Process process)
    {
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

    private static async Task DrainBoundedAsync(
        Process process,
        Task<string> standardOutputTask,
        Task<string> standardErrorTask)
    {
        Task drainTask = DrainAsync(process, standardOutputTask, standardErrorTask);
        await Task.WhenAny(drainTask, Task.Delay(TerminationTimeout)).ConfigureAwait(false);
    }

    private static async Task DrainAsync(
        Process process,
        Task<string> standardOutputTask,
        Task<string> standardErrorTask)
    {
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await Task.WhenAll(standardOutputTask, standardErrorTask).ConfigureAwait(false);
        }
        catch (Exception exception) when (
            exception is InvalidOperationException or IOException or ObjectDisposedException)
        {
        }
    }

    private static string FormatDiagnostic(string diagnostic)
    {
        const int maximumLength = 2048;
        string value = diagnostic.Trim();

        if (value.Length <= maximumLength)
        {
            return value;
        }

        return string.Concat(value.AsSpan(0, maximumLength), "…");
    }
}

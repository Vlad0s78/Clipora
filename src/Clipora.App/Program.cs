using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace Clipora.App;

/// <summary>
/// Точка входа с перенаправлением повторных запусков в уже открытое окно.
/// </summary>
public static class Program
{
    private const string InstanceKey = "Clipora.SingleInstance";
    private const uint RedirectTimeoutMilliseconds = 10_000;

    [STAThread]
    private static void Main()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();

        if (TryRedirectToPrimaryInstance())
        {
            return;
        }

        Application.Start(parameters =>
        {
            DispatcherQueueSynchronizationContext context = new(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
    }

    // Сбой перенаправления не должен мешать запуску: приложение просто откроется вторым окном.
    private static bool TryRedirectToPrimaryInstance()
    {
        try
        {
            AppInstance primaryInstance = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (primaryInstance.IsCurrent)
            {
                primaryInstance.Activated += (_, arguments) => App.HandleRedirectedActivation(arguments);
                return false;
            }

            RedirectActivationTo(AppInstance.GetCurrent().GetActivatedEventArgs(), primaryInstance);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Ожидание завершения перенаправления через COM-совместимое ожидание: STA-поток не должен блокироваться.
    // Событие сигналит и при ошибке, а само ожидание ограничено, иначе процесс навсегда остался бы в фоне без окна.
    private static void RedirectActivationTo(AppActivationArguments arguments, AppInstance primaryInstance)
    {
        ManualResetEvent completed = new(initialState: false);
        Task redirect = Task.Run(async () =>
        {
            try
            {
                await primaryInstance.RedirectActivationToAsync(arguments);
            }
            finally
            {
                completed.Set();
            }
        });

        int result = CoWaitForMultipleObjects(
            0,
            RedirectTimeoutMilliseconds,
            1,
            [completed.SafeWaitHandle.DangerousGetHandle()],
            out _);
        Marshal.ThrowExceptionForHR(result);
        redirect.GetAwaiter().GetResult();
        completed.Dispose();
    }

    [DllImport("Ole32.dll")]
    private static extern int CoWaitForMultipleObjects(
        uint flags,
        uint timeout,
        uint handleCount,
        nint[] handles,
        out uint handleIndex);
}

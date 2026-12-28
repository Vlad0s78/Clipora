using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Clipora.App.Localization;
using Clipora.App.Services;
using Clipora.App.ViewModels;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Clipora.Core.Services;
using Clipora.FFmpeg;
using Clipora.Media;
using Clipora.Shell;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.Globalization;
using Serilog;

namespace Clipora.App;

public partial class App : Application
{
    // Проводник запускает по процессу на каждый выделенный файл, и часть запросов приходит раньше готового окна.
    private static readonly ConcurrentQueue<CliporaLaunchRequest> PendingRequests = new();
    private static bool s_isReady;

    public static Window Window { get; private set; } = null!;

    public static Microsoft.UI.Dispatching.DispatcherQueue DispatcherQueue { get; private set; } = null!;

    public static IServiceProvider Services { get; private set; } = null!;

    public static nint WindowHandle => WinRT.Interop.WindowNative.GetWindowHandle(Window);

    public static T GetService<T>()
        where T : notnull
    {
        return Services.GetRequiredService<T>();
    }

    public App()
    {
        Services = ConfigureServices();
        UnhandledException += OnUnhandledException;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        ILogger<App> logger = Services.GetRequiredService<ILogger<App>>();

        try
        {
            CliporaLaunchRequest launchRequest;
            if (!CliporaCommandLine.TryParse(
                    Environment.GetCommandLineArgs().Skip(1).ToArray(),
                    out launchRequest,
                    out CliporaCommandLineError commandLineError))
            {
                logger.LogWarning(
                    "Аргументы запуска Clipora отклонены: {CommandLineError}.",
                    commandLineError);
                launchRequest = CliporaLaunchRequest.Empty;
            }

            SettingsStore settings = GetService<SettingsStore>();
            await settings.LoadAsync();
            if (!GetService<ITrimShortcutService>().TryApply(
                    settings.Current.TrimShortcuts,
                    out TrimShortcutValidationError shortcutError))
            {
                logger.LogWarning("Настройки горячих клавиш не применены: {ValidationError}", shortcutError);
            }

            string language = LanguagePolicy.Resolve(
                settings.Current.Language,
                Windows.System.UserProfile.GlobalizationPreferences.Languages);
            ApplicationLanguages.PrimaryLanguageOverride = language;
            Loc.SetLanguage(language);
            InitializeComponent();
            WorkspaceViewModel workspace = GetService<WorkspaceViewModel>();
            workspace.ApplySettings(settings.Current);

            AppVersionInfo versionInfo = Services.GetRequiredService<AppVersionInfo>();
            var tools = Services.GetRequiredService<IBundledToolResolver>().Resolve();
            logger.LogInformation(
                "Clipora {Version} build {Build} запускается. FFmpeg: {FfmpegPath}; FFprobe: {FfprobePath}",
                versionInfo.Version,
                versionInfo.Build,
                tools.FfmpegPath,
                tools.FfprobePath);

            Window = Services.GetRequiredService<MainWindow>();
            DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            Window.Closed += (_, _) =>
            {
                workspace.Dispose();
                Log.CloseAndFlush();
                Exit();
            };
            Window.Activate();
            StartEncoderWarmup(logger);

            s_isReady = true;
            PendingRequests.Enqueue(launchRequest);
            await HandlePendingRequestsAsync();
        }
        catch (Exception exception)
        {
            logger.LogCritical(exception, "Не удалось запустить Clipora.");
            Log.CloseAndFlush();
            ShowStartupError(exception);

            // Исключение из этого метода не завершает процесс: он остался бы в фоне без окна.
            Environment.Exit(1);
        }
    }

    private static void ShowStartupError(Exception exception)
    {
        const uint errorIcon = 0x10;
        const uint bringToFront = 0x10000;
        string message;
        try
        {
            message = exception is FileNotFoundException { FileName: { } path }
                ? Loc.F("StartupErrorFile", Path.GetFileName(path))
                : Loc.F("StartupErrorUnknown", exception.Message);
        }
        catch (Exception)
        {
            // Не прочитались даже тексты интерфейса.
            message = exception.Message;
        }

        _ = MessageBox(0, message, "Clipora", errorIcon | bringToFront);
    }

    [DllImport("User32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint owner, string text, string caption, uint type);

    /// <summary>
    /// Обрабатывает запуск второго экземпляра: файл открывается в уже работающем окне.
    /// </summary>
    internal static void HandleRedirectedActivation(AppActivationArguments activationArguments)
    {
        string? commandLine =
            (activationArguments.Data as Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs)?.Arguments;
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return;
        }

        // Первый аргумент строки активации — путь к самому приложению.
        string[] arguments = CommandLineArguments.Split(commandLine).Skip(1).ToArray();
        if (!CliporaCommandLine.TryParse(
                arguments,
                out CliporaLaunchRequest launchRequest,
                out CliporaCommandLineError commandLineError))
        {
            GetService<ILogger<App>>().LogWarning(
                "Аргументы повторного запуска отклонены: {CommandLineError}.",
                commandLineError);
            return;
        }

        PendingRequests.Enqueue(launchRequest);
        DispatcherQueue?.TryEnqueue(async () =>
        {
            BringWindowToFront();
            await HandlePendingRequestsAsync();
        });
    }

    // Запросы, накопившиеся вместе, открываются одной очередью файлов.
    private static async Task HandlePendingRequestsAsync()
    {
        if (!s_isReady)
        {
            return;
        }

        try
        {
            List<string> paths = [];
            bool compresses = false;
            while (PendingRequests.TryDequeue(out CliporaLaunchRequest? request))
            {
                if (request.VideoPath is { } path)
                {
                    paths.Add(path);
                    compresses |= request.Action is CliporaLaunchAction.Compress;
                }
            }

            WorkspaceViewModel workspace = GetService<WorkspaceViewModel>();
            if (paths.Count > 0 && await workspace.OpenAsync(paths, append: true) && compresses)
            {
                await workspace.SaveCommand.ExecuteAsync(null);
            }
        }
        catch (Exception exception)
        {
            GetService<ILogger<App>>().LogError(exception, "Не удалось открыть переданный файл.");
        }
    }

    private static void BringWindowToFront()
    {
        if (Window is null)
        {
            return;
        }

        if (Window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Window.Activate();
        SetForegroundWindow(WindowHandle);
    }

    [DllImport("User32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint windowHandle);

    private static void StartEncoderWarmup(ILogger<App> logger)
    {
        // Проба кодировщиков занимает секунды, поэтому она выполняется заранее и кэшируется в детекторе.
        _ = Task.Run(async () =>
        {
            try
            {
                IReadOnlyList<EncoderCapability> encoders = await Services
                    .GetRequiredService<IEncoderDetector>()
                    .DetectAsync(CancellationToken.None);

                // У каждого своя видеокарта: по этим строкам видно, что на ней доступно и почему выбран именно этот кодировщик.
                foreach (EncoderCapability encoder in encoders)
                {
                    logger.LogInformation(
                        "Кодировщик {Encoder}: доступен {IsAvailable}, упрощённые параметры {UsesBasicOptions}. {Diagnostic}",
                        encoder.EncoderName,
                        encoder.IsAvailable,
                        encoder.UsesBasicOptions,
                        encoder.Diagnostic);
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Не удалось заранее определить доступный кодировщик.");
            }
        });
    }

    private static IServiceProvider ConfigureServices()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AppDataPaths dataPaths = AppDataPathResolver.Resolve(AppContext.BaseDirectory, localAppData);
        Directory.CreateDirectory(dataPaths.LogDirectory);

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.FromLogContext()
            .WriteTo.File(
                Path.Combine(dataPaths.LogDirectory, "clipora-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();

        ServiceCollection services = new();
        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.AddSerilog(Log.Logger, dispose: false);
        });
        services.AddSingleton(dataPaths);
        services.AddSingleton(_ => AppVersionInfo.FromAssembly(typeof(App).Assembly));
        services.AddSingleton<IBundledToolResolver, BundledToolResolver>();
        services.AddSingleton<IFFprobeService, FfprobeService>();
        services.AddSingleton<IEncoderDetector, EncoderDetector>();
        services.AddSingleton<IFFmpegCommandBuilder, FFmpegCommandBuilder>();
        services.AddSingleton<IFFmpegRunner, FfmpegRunner>();
        services.AddSingleton<IOutputFileService, OutputFileService>();
        services.AddSingleton<ISettingsService>(_ => new JsonSettingsService(dataPaths.SettingsFilePath));
        services.AddSingleton<ITrimShortcutService, TrimShortcutService>();
        services.AddSingleton<IVideoProcessingService, VideoProcessingService>();
        services.AddSingleton<ISizeSampler, SizeSampler>();
        services.AddSingleton<IWaveformService, WaveformService>();
        services.AddSingleton<IFrameStripService>(provider => new FrameStripService(
            provider.GetRequiredService<IBundledToolResolver>(),
            dataPaths.ThumbnailCacheDirectory));
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<IFileClipboard, FileClipboard>();
        services.AddSingleton<IVideoFilePicker, VideoFilePicker>();
        services.AddSingleton<IExplorerIntegrationService>(_ => dataPaths.IsPortable
            ? new DisabledExplorerIntegrationService()
            : new ExplorerIntegrationService());
        services.AddSingleton<IOutputFolderPicker, OutputFolderPicker>();
        services.AddSingleton<IOutputFileLauncher, OutputFileLauncher>();
        services.AddSingleton<ITaskbarProgressService, TaskbarProgressService>();
        services.AddSingleton<ILogFolderLauncher>(_ => new LogFolderLauncher(dataPaths.LogDirectory));
        services.AddSingleton<WorkspaceViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }

    private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        Services.GetRequiredService<ILogger<App>>()
            .LogError(args.Exception, "Необработанная ошибка интерфейса.");
    }
}

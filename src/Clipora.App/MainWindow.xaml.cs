using System.ComponentModel;
using System.Runtime.InteropServices;
using Clipora.App.Localization;
using Clipora.App.Services;
using Clipora.App.ViewModels;
using Clipora.App.Views;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;

namespace Clipora.App;

public sealed partial class MainWindow : Window
{
    private const uint GetMinMaxInfoMessage = 0x0024;
    private const int MinimumWidthDip = WindowLayout.MinimumWidthDip;
    private const int MinimumHeightDip = WindowLayout.MinimumHeightDip;
    private const int DefaultWidthDip = 1160;
    private const int DefaultHeightDip = 780;
    private const nuint WindowSubclassId = 1;

    private readonly nint _windowHandle;
    private readonly SubclassProcedure _subclassProcedure;
    private readonly WorkspaceViewModel _workspace;
    private readonly ITrimShortcutService _shortcuts;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly SettingsStore _settings;
    private readonly ILogger<MainWindow> _logger;
    private MainView? _view;

    public MainWindow(
        WorkspaceViewModel workspace,
        SettingsViewModel settingsViewModel,
        ITrimShortcutService shortcuts,
        SettingsStore settings,
        ILogger<MainWindow> logger)
    {
        _workspace = workspace;
        _settingsViewModel = settingsViewModel;
        _shortcuts = shortcuts;
        _settings = settings;
        _logger = logger;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        AppWindow.SetIcon("Assets/AppIcon.ico");

        _windowHandle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _subclassProcedure = WindowSubclassProcedure;
        if (!SetWindowSubclass(_windowHandle, _subclassProcedure, WindowSubclassId, 0))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        Closed += OnClosed;
        AppWindow.Closing += OnAppWindowClosing;
        _workspace.CloseRequested += OnCloseRequested;
        _settingsViewModel.LanguageChanged += OnLanguageChanged;
        Host.ActualThemeChanged += (_, _) => RefreshCaptionButtons();

        RestoreLayout();
        CreateView();
        RefreshCaptionButtons();
    }

    // Все тексты берутся при создании представления, поэтому новый язык требует нового представления.
    private void CreateView()
    {
        MainView view = new(_workspace, _shortcuts, AppWindow);
        view.CloseConfirmed += OnCloseRequested;
        if (_view is not null)
        {
            _view.CloseConfirmed -= OnCloseRequested;
        }

        _view = view;
        Host.Children.Clear();
        Host.Children.Add(view);
        SetTitleBar(view.DragRegion);
    }

    private void OnLanguageChanged(object? sender, string language)
    {
        Loc.SetLanguage(language);
        _workspace.RefreshTexts();
        CreateView();
        _view!.Loaded += static (view, _) => ((MainView)view).OpenSettings();
    }

    private void RefreshCaptionButtons()
    {
        AppWindowTitleBar titleBar = AppWindow.TitleBar;
        Color text = GetColor("CliporaTextBrush");
        titleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonForegroundColor = text;
        titleBar.ButtonHoverForegroundColor = text;
        titleBar.ButtonPressedForegroundColor = text;
        titleBar.ButtonHoverBackgroundColor = GetColor("CliporaControlBrush");
        titleBar.ButtonPressedBackgroundColor = GetColor("CliporaControlBrush");
        titleBar.ButtonInactiveForegroundColor = GetColor("CliporaTextSecondaryBrush");
    }

    private Color GetColor(string key)
    {
        // Общий словарь отдаёт цвет темы приложения, а окно могло уже переключиться на другую.
        string theme = Host.ActualTheme is ElementTheme.Light ? "Light" : "Default";
        foreach (ResourceDictionary dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(theme, out object? themed) &&
                themed is ResourceDictionary resources &&
                resources.TryGetValue(key, out object? brush))
            {
                return ((SolidColorBrush)brush).Color;
            }
        }

        return ((SolidColorBrush)Application.Current.Resources[key]).Color;
    }

    private void RestoreLayout()
    {
        WindowLayout? layout = _settings.Current.WindowLayout;
        uint dpi = GetDpiForWindow(_windowHandle);
        RectInt32 workArea = GetWorkArea();
        (int x, int y, int width, int height) = WindowLayout.FitToScreen(
            (AppWindow.Position.X,
                AppWindow.Position.Y,
                ScaleDipToPixel(layout?.WidthDip ?? DefaultWidthDip, dpi),
                ScaleDipToPixel(layout?.HeightDip ?? DefaultHeightDip, dpi)),
            (workArea.X, workArea.Y, workArea.Width, workArea.Height));
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter && layout is { IsMaximized: true })
        {
            presenter.Maximize();
        }
    }

    private void SaveLayout()
    {
        try
        {
            uint dpi = GetDpiForWindow(_windowHandle);
            OverlappedPresenterState? state = (AppWindow.Presenter as OverlappedPresenter)?.State;
            WindowLayout current = new(
                Math.Max(MinimumWidthDip, ScalePixelToDip(AppWindow.Size.Width, dpi)),
                Math.Max(MinimumHeightDip, ScalePixelToDip(AppWindow.Size.Height, dpi)),
                state is OverlappedPresenterState.Maximized);

            // Развёрнутое и свёрнутое окна сообщают не свой обычный размер, поэтому он остаётся прежним.
            _settings.UpdateBeforeExit(settings => settings with
            {
                WindowLayout = state is OverlappedPresenterState.Restored
                    ? current
                    : settings.WindowLayout is { IsValid: true } saved
                        ? saved with { IsMaximized = current.IsMaximized }
                        : settings.WindowLayout,
            });
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось сохранить размер окна.");
        }
    }

    // Закрытие во время сохранения оставило бы недописанный файл, поэтому сначала нужен ответ пользователя.
    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_workspace.IsBusy)
        {
            args.Cancel = true;
            _view?.AskBeforeClosing();
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        Close();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        Closed -= OnClosed;
        AppWindow.Closing -= OnAppWindowClosing;
        SaveLayout();
        Host.Children.Clear();
        RemoveWindowSubclass(_windowHandle, _subclassProcedure, WindowSubclassId);
    }

    private nint WindowSubclassProcedure(
        nint windowHandle,
        uint message,
        nint wParam,
        nint lParam,
        nuint subclassId,
        nuint referenceData)
    {
        if (message == GetMinMaxInfoMessage && lParam != 0)
        {
            MinMaxInfo minMaxInfo = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            uint dpi = GetDpiForWindow(windowHandle);
            RectInt32 workArea = GetWorkArea();
            minMaxInfo.MinTrackSize.X = Math.Min(ScaleDipToPixel(MinimumWidthDip, dpi), workArea.Width);
            minMaxInfo.MinTrackSize.Y = Math.Min(ScaleDipToPixel(MinimumHeightDip, dpi), workArea.Height);
            Marshal.StructureToPtr(minMaxInfo, lParam, false);
            return 0;
        }

        return DefSubclassProc(windowHandle, message, wParam, lParam);
    }

    private RectInt32 GetWorkArea()
    {
        return DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
    }

    private static int ScaleDipToPixel(int value, uint dpi)
    {
        uint effectiveDpi = dpi == 0 ? 96u : dpi;
        return checked((int)(((long)value * effectiveDpi + 95) / 96));
    }

    private static int ScalePixelToDip(int value, uint dpi)
    {
        uint effectiveDpi = dpi == 0 ? 96u : dpi;
        return checked((int)(((long)value * 96) / effectiveDpi));
    }

    [DllImport("Comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(
        nint windowHandle,
        SubclassProcedure subclassProcedure,
        nuint subclassId,
        nuint referenceData);

    [DllImport("Comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(
        nint windowHandle,
        SubclassProcedure subclassProcedure,
        nuint subclassId);

    [DllImport("Comctl32.dll")]
    private static extern nint DefSubclassProc(
        nint windowHandle,
        uint message,
        nint wParam,
        nint lParam);

    [DllImport("User32.dll")]
    private static extern uint GetDpiForWindow(nint windowHandle);

    private delegate nint SubclassProcedure(
        nint windowHandle,
        uint message,
        nint wParam,
        nint lParam,
        nuint subclassId,
        nuint referenceData);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;

        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;

        public NativePoint MaxSize;

        public NativePoint MaxPosition;

        public NativePoint MinTrackSize;

        public NativePoint MaxTrackSize;
    }
}

using System.Collections.ObjectModel;
using Clipora.App.Localization;
using Clipora.App.Services;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using Clipora.Core.Services;
using Clipora.Shell;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Clipora.App.ViewModels;

public sealed partial class ShortcutOption(TrimShortcutAction action) : ObservableObject
{
    public TrimShortcutAction Action { get; } = action;

    public string Name => Loc.T(Action switch
    {
        TrimShortcutAction.PlayPause => "ShortcutPlayPause",
        TrimShortcutAction.SetStart => "SetStart",
        TrimShortcutAction.SetEnd => "SetEnd",
        TrimShortcutAction.PlayBackward => "ShortcutPlayBackward",
        TrimShortcutAction.Stop => "ShortcutStop",
        _ => "ShortcutPlayForward",
    });

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyText))]
    public partial ShortcutGesture Gesture { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyText))]
    public partial bool IsRecording { get; set; }

    public string KeyText => IsRecording ? Loc.T("ShortcutPress") : FormatKey(Gesture);

    public static string FormatKey(ShortcutGesture gesture)
    {
        return gesture == new ShortcutGesture(ShortcutKey.Space) ? Loc.T("KeySpace") : gesture.ToDisplayString();
    }
}

/// <summary>
/// Настройки применяются сразу, отдельной кнопки сохранения нет.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore _settings;
    private readonly ITrimShortcutService _shortcutService;
    private readonly IExplorerIntegrationService _explorerIntegration;
    private readonly IOutputFolderPicker _folderPicker;
    private readonly ILogFolderLauncher _logLauncher;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly AppVersionInfo _version;
    private bool _isLoading;

    public SettingsViewModel(
        SettingsStore settings,
        ITrimShortcutService shortcutService,
        IExplorerIntegrationService explorerIntegration,
        IOutputFolderPicker folderPicker,
        ILogFolderLauncher logLauncher,
        AppDataPaths dataPaths,
        AppVersionInfo version,
        ILogger<SettingsViewModel> logger)
    {
        _settings = settings;
        _shortcutService = shortcutService;
        _explorerIntegration = explorerIntegration;
        _folderPicker = folderPicker;
        _logLauncher = logLauncher;
        _version = version;
        _logger = logger;
        IsExplorerAvailable = !dataPaths.IsPortable;
        Shortcuts = new ObservableCollection<ShortcutOption>(
            Enum.GetValues<TrimShortcutAction>().Select(static action => new ShortcutOption(action)));
        Load();
    }

    /// <summary>
    /// Язык сменился: представление нужно создать заново.
    /// </summary>
    public event EventHandler<string>? LanguageChanged;

    public ObservableCollection<ShortcutOption> Shortcuts { get; }

    public bool IsExplorerAvailable { get; }

    public string VersionText => Loc.F("VersionLine", _version.Version, _version.Build);

    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOutputNear))]
    public partial bool IsOutputFixed { get; private set; }

    public bool IsOutputNear => !IsOutputFixed;

    public string OutputFolderText => _settings.Current.CustomOutputFolder is { Length: > 0 } folder
        ? Loc.F("OutputFixed", folder)
        : Loc.T("OutputFixedEmpty");

    [ObservableProperty]
    public partial bool IsExplorerEnabled { get; set; }

    public string ExplorerText => Loc.T(IsExplorerAvailable ? "ExplorerMenuText" : "ExplorerMenuPortable");

    [ObservableProperty]
    public partial string ShortcutMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    public bool IsRecording => Shortcuts.Any(static option => option.IsRecording);

    public void Load()
    {
        _isLoading = true;
        LanguageIndex = Loc.Culture.Name == LanguagePolicy.Russian ? 0 : 1;
        IsOutputFixed = _settings.Current.OutputMode is OutputMode.CustomFolder;
        IsExplorerEnabled = IsExplorerAvailable && ReadExplorerState();
        StatusText = _settings.InvalidFileBackupPath is { } backup ? Loc.F("SettingsRecovered", backup) : null;
        RefreshShortcuts();
        StopRecording();
        OnPropertyChanged(string.Empty);
        _isLoading = false;
    }

    [RelayCommand]
    private Task UseSourceFolderAsync()
    {
        IsOutputFixed = false;
        return UpdateAsync(static settings => settings with { OutputMode = OutputMode.SameFolder });
    }

    [RelayCommand]
    private async Task UseFixedFolderAsync()
    {
        if (OutputDirectoryPolicy.TryNormalizeExistingDirectory(_settings.Current.CustomOutputFolder, out _))
        {
            IsOutputFixed = true;
            await UpdateAsync(static settings => settings with { OutputMode = OutputMode.CustomFolder });
        }
        else
        {
            await ChangeFolderAsync();
        }
    }

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        try
        {
            if (await _folderPicker.PickAsync(CancellationToken.None) is { } folder)
            {
                await UpdateAsync(settings => settings with
                {
                    OutputMode = OutputMode.CustomFolder,
                    CustomOutputFolder = folder,
                });
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Не удалось открыть системный выбор папки.");
        }

        // Выбор мог быть отменён: переключатель возвращается к действующему значению.
        IsOutputFixed = _settings.Current.OutputMode is OutputMode.CustomFolder;
        OnPropertyChanged(nameof(IsOutputFixed));
        OnPropertyChanged(nameof(IsOutputNear));
        OnPropertyChanged(nameof(OutputFolderText));
    }

    [RelayCommand]
    private void ToggleRecording(ShortcutOption option)
    {
        bool starts = !option.IsRecording;
        StopRecording();
        option.IsRecording = starts;
    }

    [RelayCommand]
    private async Task ResetShortcutsAsync()
    {
        StopRecording();
        await ApplyShortcutsAsync(TrimShortcutBindings.Default);
    }

    [RelayCommand]
    private async Task OpenLogAsync()
    {
        try
        {
            await _logLauncher.OpenAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось открыть папку журналов.");
        }
    }

    public void StopRecording()
    {
        foreach (ShortcutOption option in Shortcuts)
        {
            option.IsRecording = false;
        }

        ShortcutMessage = Loc.T("ShortcutHint");
    }

    /// <summary>
    /// Записывает нажатую клавишу для выбранной команды. Занятые и неподходящие клавиши не принимаются.
    /// </summary>
    public async Task RecordAsync(ShortcutKey key)
    {
        if (Shortcuts.FirstOrDefault(static option => option.IsRecording) is not { } option)
        {
            return;
        }

        ShortcutGesture gesture = new(key);
        if (key > ShortcutKey.Space || key is ShortcutKey.None)
        {
            ShortcutMessage = Loc.T("ShortcutUnsupported");
            return;
        }

        TrimShortcutBindings bindings = _shortcutService.Current;
        if (bindings.Find(gesture) is { } owner && owner != option.Action)
        {
            ShortcutMessage = Loc.F(
                "ShortcutTaken",
                ShortcutOption.FormatKey(gesture),
                Shortcuts.First(item => item.Action == owner).Name);
            return;
        }

        StopRecording();
        await ApplyShortcutsAsync(bindings.With(option.Action, gesture));
    }

    partial void OnLanguageIndexChanged(int value)
    {
        if (_isLoading || value < 0)
        {
            return;
        }

        string language = value == 0 ? LanguagePolicy.Russian : LanguagePolicy.English;
        _ = ChangeLanguageAsync(language);
    }

    partial void OnIsExplorerEnabledChanged(bool value)
    {
        if (_isLoading)
        {
            return;
        }

        try
        {
            _explorerIntegration.SetEnabled(value, GetExecutablePath(), Loc.Culture.Name);
            StatusText = null;
            _ = UpdateAsync(settings => settings with { ExplorerIntegration = value });
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Не удалось изменить меню Проводника.");
            _isLoading = true;
            IsExplorerEnabled = ReadExplorerState();
            _isLoading = false;
            StatusText = Loc.T("ExplorerError");
        }
    }

    private static string GetExecutablePath()
    {
        return Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Clipora.exe");
    }

    private async Task ChangeLanguageAsync(string language)
    {
        await UpdateAsync(settings => settings with { Language = language });
        if (IsExplorerAvailable && IsExplorerEnabled)
        {
            try
            {
                _explorerIntegration.SetEnabled(true, GetExecutablePath(), language);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Не удалось перевести пункт меню Проводника.");
            }
        }

        LanguageChanged?.Invoke(this, language);
    }

    private async Task ApplyShortcutsAsync(TrimShortcutBindings bindings)
    {
        if (_shortcutService.TryApply(bindings, out _))
        {
            await UpdateAsync(settings => settings with { TrimShortcuts = bindings });
        }

        RefreshShortcuts();
    }

    private void RefreshShortcuts()
    {
        foreach (ShortcutOption option in Shortcuts)
        {
            option.Gesture = _shortcutService.Current.Get(option.Action);
        }
    }

    private bool ReadExplorerState()
    {
        try
        {
            return _explorerIntegration.IsEnabled(GetExecutablePath());
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось прочитать состояние меню Проводника.");
            return false;
        }
    }

    private async Task UpdateAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await _settings.UpdateAsync(change);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Не удалось сохранить настройки.");
            StatusText = Loc.T("SettingsError");
        }
    }
}

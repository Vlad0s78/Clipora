using System.Collections.ObjectModel;
using Clipora.App.Localization;
using Clipora.App.Services;
using Clipora.Core;
using Clipora.Core.Interfaces;
using Clipora.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Clipora.App.ViewModels;

/// <summary>
/// Состояние рабочего окна: открытые файлы и всё, что относится к текущему. Панель сохранения описана
/// в соседних частях класса.
/// </summary>
public sealed partial class WorkspaceViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan NoteDuration = TimeSpan.FromSeconds(3.5d);

    private readonly IFFprobeService _ffprobeService;
    private readonly IVideoProcessingService _processingService;
    private readonly IFrameStripService _frameStripService;
    private readonly IWaveformService _waveformService;
    private readonly ISizeSampler _sizeSampler;
    private readonly IVideoFilePicker _filePicker;
    private readonly IOutputFolderPicker _folderPicker;
    private readonly IOutputFileLauncher _outputLauncher;
    private readonly IFileClipboard _clipboard;
    private readonly ITaskbarProgressService _taskbarProgress;
    private readonly SettingsStore _settings;
    private readonly ILogger<WorkspaceViewModel> _logger;

    private CancellationTokenSource? _mediaCancellation;
    private CancellationTokenSource? _framesCancellation;
    private CancellationTokenSource? _noteCancellation;

    // Проводник передаёт выделенные файлы по одному, и следующий приходит, пока читается предыдущий.
    private readonly SemaphoreSlim _openGate = new(1, 1);

    public WorkspaceViewModel(
        IFFprobeService ffprobeService,
        IVideoProcessingService processingService,
        IFrameStripService frameStripService,
        IWaveformService waveformService,
        ISizeSampler sizeSampler,
        IVideoFilePicker filePicker,
        IOutputFolderPicker folderPicker,
        IOutputFileLauncher outputLauncher,
        IFileClipboard clipboard,
        ITaskbarProgressService taskbarProgress,
        SettingsStore settings,
        ILogger<WorkspaceViewModel> logger)
    {
        _ffprobeService = ffprobeService;
        _processingService = processingService;
        _frameStripService = frameStripService;
        _waveformService = waveformService;
        _sizeSampler = sizeSampler;
        _filePicker = filePicker;
        _folderPicker = folderPicker;
        _outputLauncher = outputLauncher;
        _clipboard = clipboard;
        _taskbarProgress = taskbarProgress;
        _settings = settings;
        _logger = logger;
        Clips.CollectionChanged += (_, _) => OnClipsChanged();
    }

    /// <summary>
    /// Текущий файл сменился: предпросмотр и таймлайн должны переключиться на него.
    /// </summary>
    public event EventHandler? CurrentChanged;

    public ObservableCollection<ClipViewModel> Clips { get; } = [];

    [ObservableProperty]
    public partial ClipViewModel? Current { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasClip { get; private set; }

    public bool IsEmpty => !HasClip;

    [ObservableProperty]
    public partial bool IsQueue { get; private set; }

    [ObservableProperty]
    public partial string? OpeningName { get; private set; }

    [ObservableProperty]
    public partial string? OpenErrorTitle { get; private set; }

    [ObservableProperty]
    public partial string OpenErrorText { get; private set; } = string.Empty;

    /// <summary>
    /// Короткое сообщение на месте подсказки таймлайна.
    /// </summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    public string FileTitle => Current is { } clip
        ? Loc.F("FileTitle", clip.FileName, SizeText.Format(clip.Video.FileSizeBytes))
        : string.Empty;

    public string TechLine => Current?.Video.PrimaryVideoStream is { } stream
        ? Loc.F(
            "TechLine",
            stream.DisplayWidth,
            stream.DisplayHeight,
            stream.FramesPerSecond,
            CodecNames.Format(stream.Codec))
        : string.Empty;

    public string DetailVideo => Current?.Video is { PrimaryVideoStream: { } stream } video
        ? Loc.F(
            "DetailVideoValue",
            CodecNames.Format(stream.Codec),
            (stream.BitrateBitsPerSecond ?? video.BitrateBitsPerSecond ?? 0L) / 1_000_000d)
        : string.Empty;

    public string DetailAudio => Current?.Video is { PrimaryAudioStream: { } stream } video
        ? Loc.F("DetailAudioValue", CodecNames.Format(stream.Codec), Loc.N("Tracks", video.AudioStreams.Count))
        : Loc.T("DetailNone");

    public string DetailKeyframes => Current?.Keyframes is { } keyframes
        ? keyframes.AverageInterval is { } interval
            ? Loc.F("DetailKeyframesEvery", interval)
            : Loc.T("DetailNone")
        : Loc.T("DetailKeyframesReading");

    public string DetailContainer => Path.GetExtension(Current?.Video.Path ?? string.Empty)
        .TrimStart('.')
        .ToUpperInvariant();

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        if (IsBusy)
        {
            ShowNote(Loc.T("HintBusy"));
            return;
        }

        try
        {
            IReadOnlyList<string> paths = await _filePicker.PickAsync();
            if (paths.Count > 0)
            {
                await OpenAsync(paths, append: false);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Не удалось открыть системный выбор файла.");
        }
    }

    /// <summary>
    /// Открывает файлы. При <paramref name="append"/> они добавляются к уже открытым и образуют очередь.
    /// </summary>
    public async Task<bool> OpenAsync(IReadOnlyList<string> paths, bool append)
    {
        await _openGate.WaitAsync();
        try
        {
            if (IsBusy)
            {
                ShowNote(Loc.T("HintBusy"));
                return false;
            }

            return await OpenFilesAsync(paths, append && HasClip);
        }
        finally
        {
            OpeningName = null;
            _openGate.Release();
        }
    }

    private async Task<bool> OpenFilesAsync(IReadOnlyList<string> paths, bool append)
    {
        bool replacesClips = !append;
        ClipViewModel? firstOpened = null;
        (string Path, FailureReason Reason)? firstFailure = null;
        OpenErrorTitle = null;

        foreach (string path in paths)
        {
            OpeningName = Path.GetFileName(path);
            try
            {
                if (!VideoFileSupport.IsSupportedPath(path))
                {
                    firstFailure ??= (path, FailureReason.UnsupportedFormat);
                    continue;
                }

                VideoFileInfo video = await _ffprobeService.AnalyzeAsync(path, CancellationToken.None);
                if (replacesClips)
                {
                    replacesClips = false;
                    Clips.Clear();
                }

                ClipViewModel clip = new(video);
                Clips.Add(clip);
                _logger.LogInformation("Видео открыто: {VideoPath}", video.Path);
                if (firstOpened is null)
                {
                    firstOpened = clip;
                    ReturnToSetup();
                    Select(clip);
                }
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Не удалось открыть {VideoPath}.", path);
                firstFailure ??= (path, FailureClassifier.Classify(exception));
            }
        }

        OpeningName = null;
        if (firstFailure is { } failure)
        {
            string title = Loc.F("OpenErrorTitle", Path.GetFileName(failure.Path));
            if (HasClip)
            {
                ShowNote(title);
            }
            else
            {
                OpenErrorText = DescribeOpenFailure(failure.Reason);
                OpenErrorTitle = title;
            }
        }

        return firstOpened is not null;
    }

    [RelayCommand]
    private void SelectClip(ClipViewModel clip)
    {
        Select(clip);
    }

    [RelayCommand]
    private void RemoveClip(ClipViewModel clip)
    {
        if (IsBusy)
        {
            return;
        }

        int index = Clips.IndexOf(clip);
        if (index < 0)
        {
            return;
        }

        Clips.RemoveAt(index);
        if (ReferenceEquals(clip, Current))
        {
            Select(Clips.Count > 0 ? Clips[Math.Min(index, Clips.Count - 1)] : null);
        }
    }

    /// <summary>
    /// Загружает кадры ленты для показанного участка. Прежний запрос отменяется.
    /// </summary>
    public async Task LoadFramesAsync(ClipViewModel clip, IReadOnlyList<double> positions)
    {
        CancellationTokenSource cancellation = new();
        Interlocked.Exchange(ref _framesCancellation, cancellation)?.Cancel();
        try
        {
            await _frameStripService.LoadAsync(
                clip.Video.Path,
                positions,
                new Progress<StripFrame>(frame => clip.AddFrame(frame.Seconds, frame.ImagePath)),
                cancellation.Token);
            clip.AreFramesLoading = false;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            clip.AreFramesLoading = false;
            _logger.LogWarning(exception, "Не удалось загрузить кадры для {VideoPath}.", clip.Video.Path);
        }
        finally
        {
            Interlocked.CompareExchange(ref _framesCancellation, null, cancellation);
        }
    }

    public async void ShowNote(string text)
    {
        CancellationTokenSource cancellation = new();
        Interlocked.Exchange(ref _noteCancellation, cancellation)?.Cancel();
        Note = text;
        try
        {
            await Task.Delay(NoteDuration, cancellation.Token);
            Note = null;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>
    /// Язык сменился: все готовые строки нужно составить заново.
    /// </summary>
    public void RefreshTexts()
    {
        OpenErrorTitle = null;
        Note = null;
        RefreshTracks();
        foreach (ClipViewModel clip in Clips)
        {
            clip.RefreshTexts();
        }

        OnPropertyChanged(string.Empty);
    }

    public void Dispose()
    {
        _mediaCancellation?.Cancel();
        _framesCancellation?.Cancel();
        _noteCancellation?.Cancel();
        _estimateCancellation?.Cancel();
        _saveCancellation?.Cancel();
    }

    private void Select(ClipViewModel? clip)
    {
        if (ReferenceEquals(clip, Current))
        {
            return;
        }

        if (Current is { } previous)
        {
            previous.IsCurrent = false;
            previous.PropertyChanged -= OnCurrentPropertyChanged;
        }

        Current = clip;
        HasClip = clip is not null;
        if (clip is not null)
        {
            clip.IsCurrent = true;
            clip.PropertyChanged += OnCurrentPropertyChanged;
        }

        RefreshTracks();
        RefreshFileTexts();
        RefreshPanel();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        _ = LoadMediaAsync(clip);
    }

    // Кадры грузятся первыми по запросу таймлайна, а волна и ключевые кадры читают весь файл и идут следом.
    private async Task LoadMediaAsync(ClipViewModel? clip)
    {
        CancellationTokenSource cancellation = new();
        Interlocked.Exchange(ref _mediaCancellation, cancellation)?.Cancel();
        if (clip is null)
        {
            return;
        }

        if (clip.Waveform is null && clip.Video.PrimaryAudioStream is { } audio)
        {
            try
            {
                clip.Waveform = await _waveformService.ReadAsync(
                    clip.Video.Path,
                    audio.Index,
                    new Progress<WaveformPeaks>(peaks =>
                    {
                        if (!cancellation.IsCancellationRequested)
                        {
                            clip.Waveform = peaks;
                        }
                    }),
                    cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                clip.Waveform = null;
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Не удалось прочитать звук для {VideoPath}.", clip.Video.Path);
            }
        }

        if (clip.Keyframes is null)
        {
            try
            {
                clip.Keyframes = await _ffprobeService.ReadKeyframesAsync(clip.Video.Path, cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Не удалось прочитать ключевые кадры для {VideoPath}.", clip.Video.Path);
            }
        }

        ScheduleEstimate();
    }

    private void OnCurrentPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ClipViewModel.Selection):
                // Новые границы после сохранения означают следующий фрагмент.
                if (Phase is SavePhase.Done or SavePhase.Failed && !IsQueue)
                {
                    ReturnToSetup();
                }

                if (!IsBusy && Current is { IsSaved: true } saved)
                {
                    saved.State = ClipState.Waiting;
                }

                RefreshPanel();
                ScheduleEstimate();
                break;
            case nameof(ClipViewModel.Keyframes):
                OnPropertyChanged(nameof(DetailKeyframes));
                RefreshPanel();
                break;
        }
    }

    private void OnClipsChanged()
    {
        IsQueue = Clips.Count > 1;
        RefreshPanel();
    }

    private void RefreshFileTexts()
    {
        OnPropertyChanged(nameof(FileTitle));
        OnPropertyChanged(nameof(TechLine));
        OnPropertyChanged(nameof(DetailVideo));
        OnPropertyChanged(nameof(DetailAudio));
        OnPropertyChanged(nameof(DetailKeyframes));
        OnPropertyChanged(nameof(DetailContainer));
    }

    private static string DescribeOpenFailure(FailureReason reason)
    {
        return reason switch
        {
            FailureReason.UnsupportedFormat => Loc.T("OpenErrorUnsupported"),
            FailureReason.RecordingInterrupted => Loc.T("OpenErrorInterrupted"),
            FailureReason.NoVideoStream => Loc.T("OpenErrorNoVideo"),
            FailureReason.SourceMissing => Loc.T("OpenErrorMissing"),
            FailureReason.AccessDenied => Loc.T("OpenErrorAccess"),
            _ => Loc.T("OpenErrorUnknown"),
        };
    }
}

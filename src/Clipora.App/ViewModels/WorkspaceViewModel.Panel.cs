using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Clipora.App.Localization;
using Clipora.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Clipora.App.ViewModels;

public enum SavePhase
{
    Setup,
    Busy,
    Done,
    Failed,
}

/// <content>
/// Настройка сохранения: качество, оценка размера, ключевой кадр и звуковые дорожки.
/// </content>
public sealed partial class WorkspaceViewModel
{
    private const int MaximumSamplesInsideFragment = 3;
    private const double SampleSeconds = Clipora.FFmpeg.SizeSampler.SampleSeconds;
    private static readonly TimeSpan EstimateDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SlowSample = TimeSpan.FromSeconds(20);
    private static readonly QualityLevel[] QualityOrder =
        [QualityLevel.Original, QualityLevel.Balanced, QualityLevel.Smaller];

    private CancellationTokenSource? _estimateCancellation;
    private CancellationTokenSource? _keyframeCancellation;
    private (double Position, double? Keyframe)? _quickKeyframe;

    // Выбор дорожек общий для очереди, поэтому он хранится по порядковому номеру, а не вместе с файлом.
    private readonly HashSet<int> _deselectedTracks = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSetup), nameof(IsBusy), nameof(IsDone), nameof(IsFailed))]
    public partial SavePhase Phase { get; private set; }

    public bool IsSetup => Phase is SavePhase.Setup;

    public bool IsBusy => Phase is SavePhase.Busy;

    public bool IsDone => Phase is SavePhase.Done;

    public bool IsFailed => Phase is SavePhase.Failed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QualityIndex))]
    public partial QualityLevel Quality { get; set; }

    /// <summary>
    /// Положение ползунка: 0 — «Как оригинал», 1 — «Баланс», 2 — «Меньше размер».
    /// </summary>
    public int QualityIndex
    {
        get => Array.IndexOf(QualityOrder, Quality);
        set => Quality = QualityOrder[Math.Clamp(value, 0, QualityOrder.Length - 1)];
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChooseQuality), nameof(QualityOpacity))]
    public partial bool IsLossless { get; set; }

    [ObservableProperty]
    public partial bool IsSnappingEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    public bool CanChooseQuality => !IsLossless;

    public double QualityOpacity => IsLossless ? 0.45d : 1d;

    public ObservableCollection<TrackOption> Tracks { get; } = [];

    [ObservableProperty]
    public partial bool HasTrackChoice { get; private set; }

    [ObservableProperty]
    public partial string EstimateText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EstimateNote { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string LosslessText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SaveTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SaveDetail { get; private set; } = string.Empty;

    /// <summary>
    /// Ключевой кадр, с которого начнётся сохранение без перекодирования. Пусто, пока он не найден.
    /// </summary>
    [ObservableProperty]
    public partial double? LosslessStart { get; private set; }

    [RelayCommand]
    private void BackToSetup()
    {
        ReturnToSetup();
    }

    /// <summary>
    /// Применяет сохранённый выбор при запуске.
    /// </summary>
    public void ApplySettings(AppSettings settings)
    {
        Quality = settings.Quality;
        IsSnappingEnabled = !settings.IsSnappingDisabled;
        IsMuted = settings.IsPreviewMuted;
    }

    partial void OnIsSnappingEnabledChanged(bool value)
    {
        _ = PersistAsync(settings => settings with { IsSnappingDisabled = !value });
    }

    partial void OnIsMutedChanged(bool value)
    {
        _ = PersistAsync(settings => settings with { IsPreviewMuted = value });
    }

    partial void OnQualityChanged(QualityLevel value)
    {
        ForgetSavedState();
        RefreshPanel();
        _ = PersistAsync(settings => settings with { Quality = value });
    }

    partial void OnIsLosslessChanged(bool value)
    {
        ForgetSavedState();
        RefreshPanel();
        ScheduleEstimate();
    }

    // С другими настройками готовые файлы больше не соответствуют выбору, и их снова можно сохранить.
    private void ForgetSavedState()
    {
        foreach (ClipViewModel clip in Clips.Where(static clip => clip.IsSaved))
        {
            clip.State = ClipState.Waiting;
        }
    }

    private void ReturnToSetup()
    {
        if (IsBusy)
        {
            return;
        }

        foreach (ClipViewModel clip in Clips)
        {
            clip.State = ClipState.Waiting;
            clip.Progress = 0d;
        }

        Phase = SavePhase.Setup;
        RefreshPanel();
        ScheduleEstimate();
    }

    private void RefreshTracks()
    {
        foreach (TrackOption track in Tracks)
        {
            track.PropertyChanged -= OnTrackChanged;
        }

        Tracks.Clear();
        IReadOnlyList<AudioStreamInfo> streams = Current?.Video.AudioStreams ?? [];
        for (int index = 0; index < streams.Count; index++)
        {
            TrackOption track = new()
            {
                Name = streams[index].Title ?? Loc.F("TrackNumber", index + 1),
                IsSelected = !_deselectedTracks.Contains(index),
            };
            track.PropertyChanged += OnTrackChanged;
            Tracks.Add(track);
        }

        HasTrackChoice = streams.Count > 1;
    }

    private void OnTrackChanged(object? sender, PropertyChangedEventArgs e)
    {
        for (int index = 0; index < Tracks.Count; index++)
        {
            if (Tracks[index].IsSelected)
            {
                _deselectedTracks.Remove(index);
            }
            else
            {
                _deselectedTracks.Add(index);
            }
        }

        ForgetSavedState();

        RefreshPanel();
    }

    private List<AudioStreamInfo> GetSelectedStreams(ClipViewModel clip)
    {
        return clip.Video.AudioStreams.Where((_, index) => !_deselectedTracks.Contains(index)).ToList();
    }

    private void RefreshPanel()
    {
        if (Current is not { } clip)
        {
            return;
        }

        LosslessStart = IsLossless ? FindLosslessStart(clip) : null;
        double start = LosslessStart ?? clip.Selection.Start;
        double length = clip.Selection.End - start;

        long sourceSize = SizeEstimate.GetSourceSize(clip.Video, length);
        long? estimate = IsLossless ? sourceSize : PredictSize(clip);
        bool isUnavailable = estimate is null && clip.IsEstimateUnavailable;
        EstimateText = estimate is { } size ? SizeText.Format(size) : isUnavailable ? "?" : "…";
        EstimateNote = Loc.F(
            isUnavailable ? "EstimateUnknown" : estimate is null ? "EstimatePending" : "EstimateNow",
            SizeText.Format(sourceSize));

        LosslessText = !IsLossless
            ? Loc.T("LosslessOff")
            : LosslessStart is not { } keyframe
                ? Loc.T("LosslessSearching")
                : clip.Selection.Start - keyframe < 0.005d
                    ? Loc.T("LosslessExact")
                    : Loc.F("LosslessShift", clip.Selection.Start - keyframe, TimeCode.Format(keyframe));
        SaveTitle = IsQueue ? Loc.T("SaveAll") : Loc.T("Save");
        SaveDetail = IsQueue ? Loc.N("Files", GetPendingClips().Count) : TimeCode.Format(length);
    }

    // Копия, которая вышла бы больше, не сохраняется, поэтому обещать больше исходного размера нельзя.
    private long? PredictSize(ClipViewModel clip)
    {
        long? predicted = SizeEstimate.Predict(
            clip.Samples,
            Quality,
            clip.Selection,
            SizeEstimate.GetAudioBytesPerSecond(GetSelectedStreams(clip)));
        return predicted is { } size
            ? Math.Min(size, SizeEstimate.GetSourceSize(clip.Video, clip.Selection.Length))
            : null;
    }

    private double? FindLosslessStart(ClipViewModel clip)
    {
        double start = clip.Selection.Start;
        if (start <= 0d)
        {
            return 0d;
        }

        if (clip.Keyframes is { Times.Count: > 0 } keyframes)
        {
            return keyframes.FindBefore(start) ?? 0d;
        }

        // Полный список ещё читается: ближайший ключевой кадр можно узнать отдельно и намного быстрее.
        if (_quickKeyframe is { } quick && quick.Position == start)
        {
            return quick.Keyframe;
        }

        _ = FindQuickKeyframeAsync(clip, start);
        return null;
    }

    private async Task FindQuickKeyframeAsync(ClipViewModel clip, double start)
    {
        CancellationTokenSource cancellation = new();
        Interlocked.Exchange(ref _keyframeCancellation, cancellation)?.Cancel();
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(150), cancellation.Token);
            TimeSpan? keyframe = await _ffprobeService.FindKeyframeBeforeAsync(
                clip.Video.Path,
                TimeSpan.FromSeconds(start),
                cancellation.Token);
            _quickKeyframe = (start, keyframe?.TotalSeconds ?? 0d);
            if (ReferenceEquals(clip, Current) && clip.Selection.Start == start)
            {
                RefreshPanel();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось найти ключевой кадр для {VideoPath}.", clip.Video.Path);
        }
    }

    // Замер идёт настоящим кодировщиком внутри выбранного фрагмента и уточняет оценку по мере готовности.
    private async void ScheduleEstimate()
    {
        CancellationTokenSource cancellation = new();
        Interlocked.Exchange(ref _estimateCancellation, cancellation)?.Cancel();
        if (Current is not { } clip || IsLossless || !IsSetup)
        {
            return;
        }

        try
        {
            await Task.Delay(EstimateDelay, cancellation.Token);
            TrimSelection selection = clip.Selection;
            int required = Math.Clamp(
                (int)(selection.Length / (SampleSeconds * 2d)),
                1,
                MaximumSamplesInsideFragment);
            foreach (double position in SizeEstimate.ChoosePositions(selection, required, SampleSeconds))
            {
                int inside = clip.Samples.Count(sample =>
                    sample.Position >= selection.Start && sample.Position <= selection.End);
                if (inside >= required)
                {
                    return;
                }

                long started = Stopwatch.GetTimestamp();
                clip.Samples.Add(await _sizeSampler.MeasureAsync(clip.Video, position, cancellation.Token));
                clip.IsEstimateUnavailable = false;
                if (ReferenceEquals(clip, Current))
                {
                    RefreshPanel();
                }

                // На слабом компьютере одного замера достаточно: остальные только заняли бы процессор.
                if (Stopwatch.GetElapsedTime(started) > SlowSample)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось оценить размер для {VideoPath}.", clip.Video.Path);
            clip.IsEstimateUnavailable = true;
            if (ReferenceEquals(clip, Current))
            {
                RefreshPanel();
            }
        }
    }

    private async Task PersistAsync(Func<AppSettings, AppSettings> change)
    {
        try
        {
            await _settings.UpdateAsync(change);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось сохранить настройки.");
        }
    }
}

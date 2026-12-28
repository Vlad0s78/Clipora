using Clipora.App.Localization;
using Clipora.App.Services;
using Clipora.Core;
using Clipora.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Clipora.App.ViewModels;

/// <content>
/// Сохранение одного файла или всей очереди, итог и ошибки.
/// </content>
public sealed partial class WorkspaceViewModel
{
    private static readonly TimeSpan CopiedDuration = TimeSpan.FromSeconds(2d);

    private CancellationTokenSource? _saveCancellation;
    private TaskCompletionSource? _saveCompletion;
    private IReadOnlyList<ClipViewModel> _savingClips = [];

    // Папка, выбранная после ошибки, действует до закрытия программы и не меняет настройки.
    private string? _temporaryOutputFolder;

    /// <summary>
    /// Все файлы сохранены, и пользователь просил закрыть окно после этого.
    /// </summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressText), nameof(CloseText))]
    public partial double SaveProgress { get; private set; }

    public string ProgressText => Loc.F("Percent", (int)Math.Round(SaveProgress));

    public string CloseText => Loc.F("CloseText", (int)Math.Round(SaveProgress));

    [ObservableProperty]
    public partial string BusyTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string TimeLeftText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSavingQueue { get; private set; }

    [ObservableProperty]
    public partial bool ClosesAfterSaving { get; private set; }

    [ObservableProperty]
    public partial string ResultTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ResultText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? ResultReason { get; private set; }

    [ObservableProperty]
    public partial string? ResultFileName { get; private set; }

    [ObservableProperty]
    public partial string ResultPlace { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCopied))]
    public partial bool IsCopied { get; private set; }

    public bool IsNotCopied => !IsCopied;

    [ObservableProperty]
    public partial string CopyTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorTitle { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorReason { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorAction { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanChooseFolder { get; private set; }

    [RelayCommand]
    private Task SaveAsync()
    {
        return SaveClipsAsync(GetPendingClips());
    }

    [RelayCommand]
    private Task SaveCurrentAsync()
    {
        return Current is { } clip ? SaveClipsAsync([clip]) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task RetryAsync()
    {
        ClipViewModel[] remaining = _savingClips.Where(clip => !clip.IsSaved && Clips.Contains(clip)).ToArray();
        return SaveClipsAsync(remaining.Length > 0 ? remaining : GetPendingClips());
    }

    [RelayCommand]
    private async Task ChooseFolderAsync()
    {
        try
        {
            if (await _folderPicker.PickAsync(CancellationToken.None) is { } folder)
            {
                _temporaryOutputFolder = folder;
                await RetryAsync();
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Не удалось открыть системный выбор папки.");
        }
    }

    [RelayCommand]
    private void CancelSaving()
    {
        _saveCancellation?.Cancel();
    }

    /// <summary>
    /// Отменяет сохранение и дожидается, пока недописанный файл будет удалён.
    /// </summary>
    public Task StopSavingAsync()
    {
        Task completion = _saveCompletion?.Task ?? Task.CompletedTask;
        CancelSaving();
        return completion;
    }

    public void CloseAfterSaving()
    {
        ClosesAfterSaving = true;
        BusyTitle = Loc.T("BusyClosing");
    }

    [RelayCommand]
    private async Task ShowInFolderAsync()
    {
        if (GetSavedPaths() is not [string path, ..])
        {
            return;
        }

        try
        {
            await _outputLauncher.RevealAsync(path, CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось показать результат в Проводнике: {OutputPath}.", path);
        }
    }

    [RelayCommand]
    private async Task CopyResultAsync()
    {
        try
        {
            await _clipboard.CopyAsync(GetSavedPaths());
            IsCopied = true;
            await Task.Delay(CopiedDuration);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Не удалось скопировать результат в буфер обмена.");
        }
        finally
        {
            IsCopied = false;
        }
    }

    // После отмены очереди готовые файлы остаются готовыми, и повторно сохраняются только остальные.
    private IReadOnlyList<ClipViewModel> GetPendingClips()
    {
        ClipViewModel[] pending = Clips.Where(static clip => !clip.IsSaved).ToArray();
        return pending.Length > 0 ? pending : [.. Clips];
    }

    private string[] GetSavedPaths()
    {
        return _savingClips
            .Where(static clip => clip.IsSaved && clip.Result is not null)
            .Select(static clip => clip.Result!.OutputPath)
            .ToArray();
    }

    private async Task SaveClipsAsync(IReadOnlyList<ClipViewModel> clips)
    {
        if (IsBusy || clips.Count == 0)
        {
            return;
        }

        _estimateCancellation?.Cancel();
        CancellationTokenSource cancellation = new();
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _saveCancellation = cancellation;
        _saveCompletion = completion;
        _savingClips = clips;
        IsSavingQueue = clips.Count > 1;
        ClosesAfterSaving = false;
        SaveProgress = 0d;
        TimeLeftText = Loc.T("LeftUnknown");
        foreach (ClipViewModel clip in Clips)
        {
            clip.IsQueueBusy = true;
            if (clips.Contains(clip))
            {
                clip.State = ClipState.Waiting;
                clip.Progress = 0d;
                clip.Result = null;
            }
        }

        Phase = SavePhase.Busy;
        (ClipViewModel Clip, Exception Error)? firstFailure = null;
        try
        {
            SystemSleepBlocker.Acquire();
            _taskbarProgress.SetProgress(0d);
            double total = clips.Sum(static clip => clip.Selection.Length);
            double finished = 0d;
            for (int index = 0; index < clips.Count; index++)
            {
                ClipViewModel clip = clips[index];
                if (!ClosesAfterSaving)
                {
                    BusyTitle = IsSavingQueue
                        ? Loc.F("BusyQueue", index + 1, clips.Count)
                        : Loc.T(clip.IsWhole ? "BusyFile" : "BusyFragment");
                }

                if (IsSavingQueue)
                {
                    Select(clip);
                }

                try
                {
                    double before = finished;
                    clip.State = ClipState.Saving;
                    clip.Result = await SaveClipAsync(
                        clip,
                        new Progress<EncodeProgress>(progress =>
                        {
                            if (IsBusy && clip.IsSaving)
                            {
                                ReportProgress(clip, progress, before, total);
                            }
                        }),
                        cancellation.Token);
                    clip.Progress = 1d;
                    clip.State = ClipState.Saved;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    _logger.LogError(exception, "Не удалось сохранить {VideoPath}.", clip.Video.Path);
                    clip.State = ClipState.Failed;
                    firstFailure ??= (clip, exception);

                    // Без места на диске остальные файлы ждёт то же самое.
                    if (FailureClassifier.Classify(exception) is FailureReason.NoSpace)
                    {
                        break;
                    }
                }

                finished += clip.Selection.Length;
            }

            Phase = firstFailure is null ? SavePhase.Done : SavePhase.Failed;
            if (firstFailure is { } failure)
            {
                DescribeFailure(failure.Clip, failure.Error);
            }
            else
            {
                DescribeResult();
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Сохранение отменено.");
            foreach (ClipViewModel clip in clips.Where(static clip => !clip.IsSaved))
            {
                clip.State = ClipState.Waiting;
                clip.Progress = 0d;
            }

            Phase = SavePhase.Setup;
        }
        finally
        {
            SystemSleepBlocker.Release();
            _taskbarProgress.Clear();
            foreach (ClipViewModel clip in Clips)
            {
                clip.IsQueueBusy = false;
            }

            _saveCancellation = null;
            completion.TrySetResult();
        }

        RefreshPanel();
        if (Phase is SavePhase.Done && ClosesAfterSaving)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        ClosesAfterSaving = false;
    }

    private async Task<VideoProcessingResult> SaveClipAsync(
        ClipViewModel clip,
        IProgress<EncodeProgress> progress,
        CancellationToken cancellationToken)
    {
        string? outputFolder = GetOutputFolder();
        TrimRange? range = null;
        if (!clip.IsWhole)
        {
            double start = clip.Selection.Start;
            if (IsLossless && start > 0d)
            {
                TimeSpan? keyframe = clip.Keyframes?.FindBefore(start) is { } known
                    ? TimeSpan.FromSeconds(known)
                    : await _ffprobeService.FindKeyframeBeforeAsync(
                        clip.Video.Path,
                        TimeSpan.FromSeconds(start),
                        cancellationToken);
                start = keyframe?.TotalSeconds ?? 0d;
            }

            TimeSpan end = TimeSpan.FromSeconds(clip.Selection.End);
            range = new TrimRange(
                TimeSpan.FromSeconds(start),
                end < clip.Video.Duration ? end : clip.Video.Duration);
        }

        ThrowIfDiskIsTooSmall(clip, outputFolder);
        List<AudioStreamInfo> streams = GetSelectedStreams(clip);
        VideoProcessingResult result = await _processingService.ProcessAsync(
            new ProcessingRequest(
                clip.Video,
                range,
                IsLossless,
                Quality,
                Loc.T(range is not null ? "SuffixFragment" : IsLossless ? "SuffixCopy" : "SuffixWhole"),
                outputFolder,
                streams.Count == clip.Video.AudioStreams.Count
                    ? null
                    : streams.Select(static stream => stream.Index).ToHashSet()),
            progress,
            cancellationToken);
        _logger.LogInformation(
            "Сохранено: {SourcePath} -> {OutputPath}, {OutputSize} байт. Качество: {Quality}; кодировщик: {Encoder}; декодирование на видеокарте: {HardwareDecoding}.",
            clip.Video.Path,
            result.OutputPath,
            result.OutputSizeBytes,
            Quality,
            result.EncoderName ?? "без перекодирования",
            result.UsedHardwareDecoding);
        if (result.HardwareFailure is { } failure)
        {
            _logger.LogWarning("Видеокарта не справилась, файл сжат на процессоре: {Failure}", failure);
        }

        return result;
    }

    private string? GetOutputFolder()
    {
        string? folder = _temporaryOutputFolder ??
            (_settings.Current.OutputMode is OutputMode.CustomFolder ? _settings.Current.CustomOutputFolder : null);
        if (folder is null)
        {
            return null;
        }

        return OutputDirectoryPolicy.TryNormalizeExistingDirectory(folder, out string? normalized)
            ? normalized
            : throw new DirectoryNotFoundException($"The output folder '{folder}' is unavailable.");
    }

    // Лучше предупредить сразу, чем через десять минут работы.
    private void ThrowIfDiskIsTooSmall(ClipViewModel clip, string? outputFolder)
    {
        string folder = outputFolder ?? Path.GetDirectoryName(clip.Video.Path) ?? string.Empty;
        long required = (IsLossless ? null : PredictSize(clip)) ??
            SizeEstimate.GetSourceSize(clip.Video, clip.Selection.Length);
        if (TryGetFreeSpace(folder) is { } free && free < required)
        {
            throw new NoSpaceException(required, free, Path.GetPathRoot(folder) ?? folder);
        }
    }

    private static long? TryGetFreeSpace(string folder)
    {
        try
        {
            return Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } root && !root.StartsWith(@"\\", StringComparison.Ordinal)
                ? new DriveInfo(root).AvailableFreeSpace
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void ReportProgress(ClipViewModel clip, EncodeProgress progress, double finished, double total)
    {
        clip.Progress = Math.Clamp(progress.Percent / 100d, 0d, 1d);
        double done = finished + clip.Progress * clip.Selection.Length;
        SaveProgress = total > 0d ? done / total * 100d : 0d;
        _taskbarProgress.SetProgress(SaveProgress);
        if (progress.Speed > 0d)
        {
            TimeLeftText = FormatTimeLeft((total - done) / progress.Speed);
        }
    }

    private static string FormatTimeLeft(double seconds)
    {
        int left = (int)Math.Ceiling(Math.Clamp(seconds, 1d, 359_999d));
        return left switch
        {
            < 60 => Loc.F("LeftSeconds", left),
            < 3600 => Loc.F("LeftMinutes", left / 60, left % 60),
            _ => Loc.F("LeftHours", left / 3600, left / 60 % 60),
        };
    }

    private void DescribeResult()
    {
        CopyTitle = Loc.T(_savingClips.Count > 1 ? "CopyFiles" : "CopyFile");
        VideoProcessingResult first = _savingClips[0].Result!;
        string folder = GetFolderName(first.OutputPath);
        if (_savingClips.Count > 1)
        {
            ResultTitle = Loc.T("AllSaved");
            ResultText = SizeText.Format(_savingClips.Sum(static clip => clip.Result?.OutputSizeBytes ?? 0L));
            ResultReason = null;
            ResultFileName = null;
            ResultPlace = Loc.F(
                "AllSavedPlace",
                SizeText.Format(_savingClips.Sum(static clip => clip.Video.FileSizeBytes)),
                folder);
            return;
        }

        ClipViewModel saved = _savingClips[0];
        double length = saved.Selection.End - (IsLossless ? LosslessStart ?? saved.Selection.Start : saved.Selection.Start);
        ResultTitle = Loc.T(first.DiscardedSizeBytes is null ? "Saved" : "SavedOriginal");
        ResultText = first.DiscardedSizeBytes is null
            ? SizeText.FormatChange(saved.Video.FileSizeBytes, first.OutputSizeBytes)
            : SizeText.Format(first.OutputSizeBytes);
        ResultReason = first.DiscardedSizeBytes is { } discarded
            ? Loc.F("SavedOriginalReason", SizeText.Format(discarded))
            : null;
        ResultFileName = Path.GetFileName(first.OutputPath);
        ResultPlace = Loc.F("SavedPlace", folder, TimeCode.Format(length));
    }

    private void DescribeFailure(ClipViewModel clip, Exception error)
    {
        FailureReason reason = error is NoSpaceException ? FailureReason.NoSpace : FailureClassifier.Classify(error);
        string folder = _temporaryOutputFolder ??
            (_settings.Current.OutputMode is OutputMode.CustomFolder ? _settings.Current.CustomOutputFolder : null) ??
            Path.GetDirectoryName(clip.Video.Path) ??
            string.Empty;
        (ErrorTitle, ErrorReason, ErrorAction) = reason switch
        {
            FailureReason.NoSpace => (
                Loc.T("ErrorNoSpaceTitle"),
                error is NoSpaceException space
                    ? Loc.F(
                        "ErrorNoSpaceReason",
                        SizeText.Format(space.RequiredBytes),
                        space.Drive.TrimEnd('\\'),
                        SizeText.Format(space.FreeBytes))
                    : Loc.T("ErrorNoSpaceReasonShort"),
                Loc.T("ErrorNoSpaceAction")),
            FailureReason.AccessDenied => (
                Loc.T("ErrorAccessTitle"),
                Loc.F("ErrorAccessReason", folder),
                Loc.T("ErrorFolderAction")),
            FailureReason.OutputFolderMissing => (
                Loc.T("ErrorFolderTitle"),
                Loc.F("ErrorFolderReason", folder),
                Loc.T("ErrorFolderAction")),
            FailureReason.SourceMissing => (
                Loc.T("ErrorSourceTitle"),
                Loc.F("ErrorSourceReason", clip.FileName),
                Loc.T("ErrorSourceAction")),
            FailureReason.EncoderUnavailable => (
                Loc.T("ErrorEncoderTitle"),
                Loc.T("ErrorEncoderReason"),
                Loc.T("ErrorEncoderAction")),
            _ => (Loc.T("ErrorUnknownTitle"), Loc.T("ErrorUnknownReason"), Loc.T("ErrorUnknownAction")),
        };
        CanChooseFolder = reason is FailureReason.NoSpace or FailureReason.AccessDenied or
            FailureReason.OutputFolderMissing;
        if (_savingClips.Count > 1)
        {
            ErrorReason = string.Join(
                " ",
                Loc.F(
                    "ErrorQueueReason",
                    _savingClips.Count(static item => item.IsSaved),
                    _savingClips.Count,
                    clip.FileName),
                ErrorReason);
        }
    }

    private static string GetFolderName(string path)
    {
        string folder = Path.GetDirectoryName(path) ?? string.Empty;
        string name = Path.GetFileName(folder);
        return name.Length > 0 ? name : folder;
    }

    private sealed class NoSpaceException(long requiredBytes, long freeBytes, string drive)
        : IOException("No space left on device")
    {
        public long RequiredBytes { get; } = requiredBytes;

        public long FreeBytes { get; } = freeBytes;

        public string Drive { get; } = drive;
    }
}

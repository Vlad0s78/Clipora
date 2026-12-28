using Clipora.App.Localization;
using Clipora.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Clipora.App.ViewModels;

public enum ClipState
{
    Waiting,
    Saving,
    Saved,
    Failed,
}

/// <summary>
/// Открытый файл: границы, масштаб таймлайна, загруженные кадры, волна и результат сохранения.
/// </summary>
public sealed partial class ClipViewModel : ObservableObject
{
    private const double WholeFileTolerance = 0.0005d;
    private const double DefaultFramesPerSecond = 30d;

    private readonly SortedList<double, string> _frames = [];

    public ClipViewModel(VideoFileInfo video)
    {
        Video = video;
        Duration = video.Duration.TotalSeconds;
        FramesPerSecond = video.PrimaryVideoStream?.FramesPerSecond is > 0d and var value
            ? value
            : DefaultFramesPerSecond;
        Selection = new TrimSelection(0d, Duration);
        Viewport = TimelineViewport.Whole(Duration);
    }

    public event EventHandler? FramesChanged;

    public VideoFileInfo Video { get; }

    public double Duration { get; }

    public double FramesPerSecond { get; }

    public TrimHistory History { get; } = new();

    public List<SizeSample> Samples { get; } = [];

    /// <summary>
    /// Замерить размер не удалось. Сохранить файл это не мешает.
    /// </summary>
    public bool IsEstimateUnavailable { get; set; }

    public IReadOnlyDictionary<double, string> Frames => _frames;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial TrimSelection Selection { get; set; }

    [ObservableProperty]
    public partial double Playhead { get; set; }

    [ObservableProperty]
    public partial TimelineViewport Viewport { get; set; }

    [ObservableProperty]
    public partial KeyframeIndex? Keyframes { get; set; }

    [ObservableProperty]
    public partial WaveformPeaks? Waveform { get; set; }

    [ObservableProperty]
    public partial bool AreFramesLoading { get; set; } = true;

    [ObservableProperty]
    public partial bool HasPreview { get; set; } = true;

    [ObservableProperty]
    public partial bool HasPreviewSound { get; set; } = true;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(IsSaving), nameof(IsSaved), nameof(CanRemove))]
    public partial ClipState State { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemove))]
    public partial bool IsQueueBusy { get; set; }

    /// <summary>
    /// Готовая доля сохранения от 0 до 1.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial double Progress { get; set; }

    public VideoProcessingResult? Result { get; set; }

    public bool IsWhole => Selection.Start <= WholeFileTolerance && Selection.End >= Duration - WholeFileTolerance;

    public string FileName => Path.GetFileName(Video.Path);

    public bool IsSaving => State is ClipState.Saving;

    public bool IsSaved => State is ClipState.Saved;

    public bool CanRemove => !IsQueueBusy && State is not ClipState.Saved;

    public string RemoveLabel => Loc.F("TabRemove", FileName);

    public string Subtitle => State switch
    {
        ClipState.Saving => Loc.F("TabSaving", (int)Math.Round(Progress * 100d)),
        ClipState.Saved => Loc.F("TabSaved", SizeText.Format(Result?.OutputSizeBytes ?? 0L)),
        ClipState.Failed => Loc.T("TabFailed"),
        _ => IsWhole
            ? Loc.F("TabWhole", TimeCode.FormatShort(Duration))
            : Loc.F("TabRange", TimeCode.FormatShort(Selection.Length), TimeCode.FormatShort(Duration)),
    };

    public void AddFrame(double seconds, string path)
    {
        _frames[seconds] = path;
        FramesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Находит ближайший по времени загруженный кадр: им заполняется место, пока не готов точный.
    /// </summary>
    public string? FindNearestFrame(double seconds, double maximumDistance)
    {
        string? nearest = null;
        double distance = maximumDistance;
        foreach ((double time, string path) in _frames)
        {
            double current = Math.Abs(time - seconds);
            if (current <= distance)
            {
                distance = current;
                nearest = path;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Применяет законченное изменение границ и запоминает прежние для отмены.
    /// </summary>
    public void Commit(TrimSelection selection)
    {
        History.Record(Selection, selection);
        Selection = selection;
    }

    public void RefreshTexts()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(RemoveLabel));
    }
}

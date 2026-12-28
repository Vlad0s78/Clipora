using System.ComponentModel;
using Clipora.App.Localization;
using Clipora.App.Playback;
using Clipora.App.ViewModels;
using Clipora.Core.Models;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Windows.UI;
using Windows.UI.Core;

namespace Clipora.App.Controls;

/// <summary>
/// Таймлайн: показывает состояние файла и превращает движения указателя в новые границы.
/// Правила захвата, прилипания и масштаба описаны и проверены в Clipora.Core.
/// </summary>
public sealed partial class TimelineView : UserControl
{
    public const double RulerHeight = 28d;
    private const double WaveHeight = 32d;
    private const double SelectionBarHeight = 20d;
    private const double SideMargin = 24d;
    private const double FieldGap = 16d;
    private const double BarStep = 3d;
    private const double BarWidth = 1.5d;
    private const double ButtonZoomFactor = 0.6d;
    private const double LongFileSeconds = 3600d;
    private const int MaximumCachedImages = 300;
    private static readonly TimeSpan FrameRequestDelay = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan AutoScrollInterval = TimeSpan.FromMilliseconds(30);

    private readonly PixelSurface _ruler;
    private readonly PixelSurface _wave;
    private readonly PixelSurface _loudWave;
    private readonly DispatcherQueueTimer _frameTimer;
    private readonly DispatcherQueueTimer _autoScrollTimer;
    private readonly Dictionary<string, BitmapImage> _images = new(StringComparer.Ordinal);
    private readonly List<Grid> _slots = [];
    private WorkspaceViewModel? _workspace;
    private PlaybackController? _playback;
    private ClipViewModel? _clip;
    private double _stripHeight = 80d;
    private TimelineTarget _drag;
    private TimelineTarget _hover;
    private double _dragOffset;
    private double _dragX;
    private bool _dragIgnoresSnapping;
    private TrimSelection _dragStartSelection;
    private bool _isMinimapDragged;
    private bool _isEditingField;

    public TimelineView()
    {
        InitializeComponent();
        _ruler = new PixelSurface(RulerImage);
        _wave = new PixelSurface(WaveImage);
        _loudWave = new PixelSurface(LoudWaveImage);
        _frameTimer = CreateTimer(FrameRequestDelay, isRepeating: false, RequestFrames);
        _autoScrollTimer = CreateTimer(AutoScrollInterval, isRepeating: true, () => ContinueDrag(scrolls: true));
        ActualThemeChanged += (_, _) => RefreshAll();
        Loaded += (_, _) => RefreshAll();
        Unloaded += (_, _) => Detach();
    }

    /// <summary>
    /// Край захвачен или отпущен: у видео появляется или исчезает подпись о показанном кадре.
    /// </summary>
    public event EventHandler<TimelineTarget>? DragChanged;

    /// <summary>
    /// Работа с полем или мышью закончена, и клавиши снова должны управлять плейхедом.
    /// </summary>
    public event EventHandler? FocusReleased;

    public double StripHeight
    {
        get => _stripHeight;
        set
        {
            if (_stripHeight != value)
            {
                _stripHeight = value;
                RefreshAll();
            }
        }
    }

    private double TrackWidth => Track.ActualWidth;

    public void Attach(WorkspaceViewModel workspace, PlaybackController playback)
    {
        _workspace = workspace;
        _playback = playback;
        workspace.PropertyChanged += OnWorkspacePropertyChanged;
        playback.IsPlayingChanged += OnIsPlayingChanged;
        RefreshPlaybackButtons();
    }

    public void Open(ClipViewModel? clip)
    {
        CancelDrag();
        if (_clip is not null)
        {
            _clip.PropertyChanged -= OnClipPropertyChanged;
            _clip.FramesChanged -= OnFramesChanged;
        }

        _clip = clip;
        _images.Clear();
        if (clip is not null)
        {
            clip.PropertyChanged += OnClipPropertyChanged;
            clip.FramesChanged += OnFramesChanged;
        }

        RefreshAll();
    }

    public void SetShortcutTips(string playKey, string startKey, string endKey)
    {
        _playKey = playKey;
        Describe(SetStartButton, Loc.T("SetStart"), startKey);
        Describe(SetEndButton, Loc.T("SetEnd"), endKey);
        Describe(FrameBackButton, Loc.T("FrameBack"), "←");
        Describe(FrameForwardButton, Loc.T("FrameForward"), "→");
        Describe(ZoomInButton, Loc.T("ZoomIn"), "+");
        Describe(ZoomOutButton, Loc.T("ZoomOut"), "−");
        RefreshPlaybackButtons();
    }

    private string _playKey = string.Empty;

    public void ZoomIn()
    {
        ZoomAround(ButtonZoomFactor);
    }

    public void ZoomOut()
    {
        ZoomAround(1d / ButtonZoomFactor);
    }

    public void SetStartHere()
    {
        if (_clip is { } clip)
        {
            (double start, double end) = TrimSelectionMath.SetStart(clip.Playhead, clip.Selection.End, clip.Duration);
            clip.Commit(new TrimSelection(start, end));
        }
    }

    public void SetEndHere()
    {
        if (_clip is { } clip)
        {
            (double start, double end) = TrimSelectionMath.SetEnd(clip.Playhead, clip.Selection.Start, clip.Duration);
            clip.Commit(new TrimSelection(start, end));
        }
    }

    /// <summary>
    /// Двигает границу, на ручке которой стоит фокус. Возвращает false, если фокус в другом месте.
    /// </summary>
    public bool TryMoveFocusedHandle(double seconds)
    {
        if (_clip is null)
        {
            return false;
        }

        if (StartHandle.FocusState is not FocusState.Unfocused)
        {
            MoveEdge(StartHandle, _clip.Selection.Start + seconds);
            return true;
        }

        if (EndHandle.FocusState is not FocusState.Unfocused)
        {
            MoveEdge(EndHandle, _clip.Selection.End + seconds);
            return true;
        }

        return false;
    }

    private static void Describe(Button button, string name, string key)
    {
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, Loc.F("TipWithKey", name, key));
    }

    private static Color GetColor(Shape shape)
    {
        return ((SolidColorBrush)shape.Fill).Color;
    }

    private DispatcherQueueTimer CreateTimer(TimeSpan interval, bool isRepeating, Action action)
    {
        DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
        timer.Interval = interval;
        timer.IsRepeating = isRepeating;
        timer.Tick += (_, _) => action();
        return timer;
    }

    private void Detach()
    {
        _frameTimer.Stop();
        _autoScrollTimer.Stop();
        Open(null);
        if (_workspace is not null)
        {
            _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        }

        if (_playback is not null)
        {
            _playback.IsPlayingChanged -= OnIsPlayingChanged;
        }
    }

    private void OnClipPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ClipViewModel.Playhead):
                RefreshPlayhead();
                break;
            case nameof(ClipViewModel.Selection):
                RefreshSelection();
                RefreshWave();
                break;
            case nameof(ClipViewModel.Viewport):
                RefreshView();
                break;
            case nameof(ClipViewModel.Waveform):
            case nameof(ClipViewModel.Keyframes):
                RefreshWave();
                break;
            case nameof(ClipViewModel.HasPreview):
                RefreshFrames();
                RefreshWave();
                break;
            case nameof(ClipViewModel.AreFramesLoading):
                RefreshHint();
                break;
        }
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(WorkspaceViewModel.IsLossless):
                RefreshWave();
                break;
            case nameof(WorkspaceViewModel.LosslessStart):
                RefreshShift();
                break;
            case nameof(WorkspaceViewModel.Note):
                RefreshHint();
                break;
            case nameof(WorkspaceViewModel.IsSnappingEnabled):
            case nameof(WorkspaceViewModel.IsMuted):
                RefreshPlaybackButtons();
                break;
        }
    }

    private void OnFramesChanged(object? sender, EventArgs e)
    {
        RefreshFrames();
    }

    private void OnIsPlayingChanged(object? sender, EventArgs e)
    {
        RefreshPlaybackButtons();
    }

    private void OnTrackSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width)
        {
            RefreshAll();
        }
    }

    private void RefreshAll()
    {
        if (_clip is null || TrackWidth <= 0d || XamlRoot is null)
        {
            return;
        }

        double width = TrackWidth;
        Track.Height = RulerHeight + _stripHeight + WaveHeight + SelectionBarHeight + 28d;
        Strip.Width = width;
        Strip.Height = _stripHeight;
        Strip.Clip = new RectangleGeometry { Rect = new Rect(0d, 0d, width, _stripHeight) };
        Canvas.SetTop(WaveImage, RulerHeight + _stripHeight);
        Canvas.SetTop(SelectionBar, RulerHeight + _stripHeight + WaveHeight + 7d);
        StartHandle.Height = _stripHeight + WaveHeight + 16d;
        EndHandle.Height = StartHandle.Height;
        Surface.Width = width + SideMargin * 2d;
        Surface.Height = RulerHeight + _stripHeight + WaveHeight + SelectionBarHeight;
        PlayheadLine.Height = _stripHeight + 36d;
        PlayheadRing.Height = PlayheadLine.Height + 1d;
        DimBefore.Height = _stripHeight;
        DimAfter.Height = _stripHeight;
        double fieldTop = RulerHeight + _stripHeight + WaveHeight + SelectionBarHeight + 2d;
        double fieldWidth = _clip.Duration >= LongFileSeconds ? 92d : 68d;
        foreach (StackPanel field in new[] { StartField, LengthField, EndField })
        {
            Canvas.SetTop(field, fieldTop);
        }

        StartBox.Width = fieldWidth;
        LengthBox.Width = fieldWidth;
        EndBox.Width = fieldWidth;
        PlayheadText.Width = _clip.Duration >= LongFileSeconds ? 112d : 76d;
        RefreshView();
    }

    // Масштаб или прокрутка изменились: всё, что привязано ко времени, встаёт на новые места.
    private void RefreshView()
    {
        if (_clip is null || TrackWidth <= 0d || XamlRoot is null)
        {
            return;
        }

        RefreshRuler();
        RefreshFrames();
        RefreshWave();
        RefreshSelection();
        RefreshHint();
        _frameTimer.Stop();
        _frameTimer.Start();
    }

    private void RefreshRuler()
    {
        TimelineViewport viewport = _clip!.Viewport;
        double width = TrackWidth;
        double pixelsPerSecond = viewport.PixelsPerSecond(width);
        RulerScale scale = TimelineRuler.ChooseScale(pixelsPerSecond, _clip.Duration);
        Color color = GetColor(TickColor);

        _ruler.Begin(width, RulerHeight, XamlRoot.RasterizationScale);
        long first = (long)Math.Ceiling(viewport.Start / scale.Minor - 0.000001d);
        long last = (long)Math.Floor(viewport.End / scale.Minor + 0.000001d);
        int labelIndex = 0;
        for (long index = first; index <= last; index++)
        {
            double seconds = index * scale.Minor;
            double x = viewport.ToX(seconds, width);
            RulerTick tick = TimelineRuler.GetTick(index, scale);
            double height = tick switch
            {
                RulerTick.Major => 10d,
                RulerTick.Middle => 7d,
                _ => 4d,
            };
            _ruler.Fill(Math.Min(x - 0.5d, width - 1d), RulerHeight - 1d - height, 1d, height, color);
            if (tick is RulerTick.Major)
            {
                PlaceLabel(labelIndex++, x, TimelineRuler.FormatLabel(seconds, scale, _clip.Duration));
            }
        }

        _ruler.End();
        for (; labelIndex < LabelsCanvas.Children.Count; labelIndex++)
        {
            LabelsCanvas.Children[labelIndex].Visibility = Visibility.Collapsed;
        }
    }

    private void PlaceLabel(int index, double x, string text)
    {
        const double labelWidth = 80d;
        if (index == LabelsCanvas.Children.Count)
        {
            LabelsCanvas.Children.Add(new TextBlock
            {
                Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
                LineHeight = 16d,
                Width = labelWidth,
                TextAlignment = TextAlignment.Center,
            });
        }

        TextBlock label = (TextBlock)LabelsCanvas.Children[index];
        label.Text = text;
        label.Visibility = Visibility.Visible;
        Canvas.SetLeft(label, x - labelWidth / 2d);
    }

    private void RefreshFrames()
    {
        if (_clip is not { } clip || TrackWidth <= 0d)
        {
            return;
        }

        int used = 0;
        if (clip.HasPreview)
        {
            (double slotWidth, double slotSeconds) = GetSlot(clip);
            foreach (int index in GetVisibleSlots(clip, slotSeconds))
            {
                Grid slot = GetSlotElement(used++);
                slot.Width = slotWidth - 2d;
                slot.Height = _stripHeight;
                Canvas.SetLeft(slot, clip.Viewport.ToX(index * slotSeconds, TrackWidth) + 1d);
                double position = GetFramePosition(clip, index, slotSeconds);
                string? path = clip.Frames.TryGetValue(position, out string? exact)
                    ? exact
                    : clip.FindNearestFrame(position, slotSeconds * 1.5d);
                ((Image)slot.Children[0]).Source = path is null ? null : GetImage(path);
            }
        }

        for (; used < _slots.Count; used++)
        {
            _slots[used].Visibility = Visibility.Collapsed;
        }
    }

    private (double Width, double Seconds) GetSlot(ClipViewModel clip)
    {
        double width = _stripHeight * 16d / 9d;
        return (width, width / clip.Viewport.PixelsPerSecond(TrackWidth));
    }

    private static IEnumerable<int> GetVisibleSlots(ClipViewModel clip, double slotSeconds)
    {
        int first = (int)Math.Floor(clip.Viewport.Start / slotSeconds);
        int last = (int)Math.Ceiling(clip.Viewport.End / slotSeconds);
        return Enumerable.Range(first, Math.Max(0, last - first));
    }

    private static double GetFramePosition(ClipViewModel clip, int slot, double slotSeconds)
    {
        double position = Math.Min((slot + 0.5d) * slotSeconds, clip.Duration - 0.05d);
        return Math.Round(Math.Max(0d, position), 3);
    }

    private Grid GetSlotElement(int index)
    {
        if (index == _slots.Count)
        {
            Grid created = (Grid)((DataTemplate)Resources["FrameSlotTemplate"]).LoadContent();
            _slots.Add(created);
            FramesCanvas.Children.Add(created);
        }

        Grid slot = _slots[index];
        slot.Visibility = Visibility.Visible;
        return slot;
    }

    private BitmapImage GetImage(string path)
    {
        if (!_images.TryGetValue(path, out BitmapImage? image))
        {
            if (_images.Count >= MaximumCachedImages)
            {
                _images.Clear();
            }

            image = new BitmapImage(new Uri(path));
            _images[path] = image;
        }

        return image;
    }

    private void RequestFrames()
    {
        if (_clip is not { } clip || _workspace is null || TrackWidth <= 0d)
        {
            return;
        }

        double slotSeconds = GetSlot(clip).Seconds;
        double[] missing = GetVisibleSlots(clip, slotSeconds)
            .Select(index => GetFramePosition(clip, index, slotSeconds))
            .Where(position => !clip.Frames.ContainsKey(position))
            .Distinct()
            .ToArray();
        if (missing.Length > 0)
        {
            _ = _workspace.LoadFramesAsync(clip, missing);
        }
    }

    private void RefreshWave()
    {
        if (_clip is not { } clip || _workspace is null || TrackWidth <= 0d || XamlRoot is null)
        {
            return;
        }

        double scale = XamlRoot.RasterizationScale;
        _wave.Begin(TrackWidth, WaveHeight, scale);
        DrawBars(_wave, clip, centerY: 20d, maximumHeight: 20d);
        if (_workspace.IsLossless && clip.Keyframes is { } keyframes)
        {
            DrawKeyframes(clip, keyframes);
        }

        _wave.End();

        LoudWaveImage.Visibility = clip.HasPreview ? Visibility.Collapsed : Visibility.Visible;
        if (!clip.HasPreview)
        {
            _loudWave.Begin(TrackWidth, _stripHeight, scale);
            DrawBars(_loudWave, clip, _stripHeight / 2d, _stripHeight - 12d);
            _loudWave.End();
        }

        // На крупной волне приглушение спрятало бы её цвет, поэтому оно нужно только кадрам.
        double dim = clip.HasPreview ? 1d : 0d;
        DimBefore.Opacity = dim;
        DimAfter.Opacity = dim;
    }

    private void DrawBars(PixelSurface surface, ClipViewModel clip, double centerY, double maximumHeight)
    {
        if (clip.Waveform is not { } waveform)
        {
            return;
        }

        const double quietest = 0.04d;
        Color outside = GetColor(WaveColor);
        Color inside = GetColor(SelectionBar);
        double seconds = BarStep / clip.Viewport.PixelsPerSecond(TrackWidth);
        for (double x = 0d; x < TrackWidth; x += BarStep)
        {
            double time = clip.Viewport.ToSeconds(x, TrackWidth);
            double height = Math.Max(quietest, waveform.GetAmplitude(time, time + seconds)) * maximumHeight;
            bool isInside = time >= clip.Selection.Start && time < clip.Selection.End;
            surface.Fill(x, centerY - height / 2d, BarWidth, height, isInside ? inside : outside);
        }
    }

    private void DrawKeyframes(ClipViewModel clip, KeyframeIndex keyframes)
    {
        const double minimumDensity = 0.8d;
        const double diamondGap = 16d;
        double pixelsPerSecond = clip.Viewport.PixelsPerSecond(TrackWidth);
        if (pixelsPerSecond <= minimumDensity)
        {
            return;
        }

        Color color = GetColor(KeyframeColor);
        bool usesDiamonds = (keyframes.AverageInterval ?? double.MaxValue) * pixelsPerSecond >= diamondGap;
        foreach (double time in keyframes.Times)
        {
            double x = clip.Viewport.ToX(time, TrackWidth);
            if (x < -4d || x > TrackWidth + 4d)
            {
                continue;
            }

            if (usesDiamonds)
            {
                _wave.FillDiamond(x, 4.5d, 3.5d, color);
            }
            else
            {
                _wave.Fill(x - 0.5d, 1d, 1d, 6d, color);
            }
        }
    }

    private void RefreshSelection()
    {
        if (_clip is not { } clip || TrackWidth <= 0d)
        {
            return;
        }

        double width = TrackWidth;
        TrimSelection selection = clip.Selection;
        double startX = clip.Viewport.ToX(selection.Start, width);
        double endX = clip.Viewport.ToX(selection.End, width);
        double visibleStart = Math.Clamp(startX, 0d, width);
        double visibleEnd = Math.Clamp(endX, 0d, width);

        DimBefore.Width = visibleStart;
        DimAfter.Width = width - visibleEnd;
        Canvas.SetLeft(DimAfter, visibleEnd);
        SelectionBar.Width = Math.Max(0d, visibleEnd - visibleStart);
        Canvas.SetLeft(SelectionBar, visibleStart);
        PlaceHandle(StartHandle, startX, startX - TrimHandle.HandleWidth);
        PlaceHandle(EndHandle, endX, endX);
        StartHandle.Describe(selection.Start, clip.Duration);
        EndHandle.Describe(selection.End, clip.Duration);
        if (!_isEditingField)
        {
            StartBox.Text = TimeCode.Format(selection.Start);
            EndBox.Text = TimeCode.Format(selection.End);
            LengthBox.Text = TimeCode.Format(selection.Length);
        }

        PlaceFields(visibleStart, visibleEnd);
        RefreshShift();
        RefreshPlayhead();
        RefreshDragTip(startX, endX);
    }

    private void PlaceHandle(TrimHandle handle, double edgeX, double left)
    {
        handle.Visibility = edgeX is var x && x > -0.6d && x < TrackWidth + 0.6d
            ? Visibility.Visible
            : Visibility.Collapsed;
        Canvas.SetLeft(handle, left);
    }

    // «Начало» прижато к левой ручке снаружи, «Конец» к правой, «Длительность» между ними. Поля не накладываются.
    private void PlaceFields(double startX, double endX)
    {
        double startWidth = MeasureWidth(StartField);
        double lengthWidth = MeasureWidth(LengthField);
        double endWidth = MeasureWidth(EndField);
        double minimumLeft = startWidth + FieldGap;
        double maximumLeft = Math.Max(minimumLeft, TrackWidth - endWidth - FieldGap - lengthWidth);
        double lengthLeft = Math.Clamp((startX + endX - lengthWidth) / 2d, minimumLeft, maximumLeft);
        Canvas.SetLeft(LengthField, lengthLeft);
        Canvas.SetLeft(StartField, Math.Clamp(startX - startWidth, 0d, lengthLeft - startWidth - FieldGap));
        double minimumEnd = lengthLeft + lengthWidth + FieldGap;
        Canvas.SetLeft(EndField, Math.Clamp(endX, minimumEnd, Math.Max(minimumEnd, TrackWidth - endWidth)));
    }

    private static double MeasureWidth(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    // Штриховка показывает, сколько лишнего попадёт в файл без перекодирования.
    private void RefreshShift()
    {
        ShiftCanvas.Children.Clear();
        if (_clip is not { } clip || _workspace?.LosslessStart is not { } keyframe || TrackWidth <= 0d)
        {
            return;
        }

        const double step = 8d;
        double left = Math.Max(-2d, clip.Viewport.ToX(keyframe, TrackWidth));
        double right = Math.Min(TrackWidth + 2d, clip.Viewport.ToX(clip.Selection.Start, TrackWidth));
        if (right - left <= 0.5d)
        {
            return;
        }

        GeometryGroup lines = new();
        for (double x = left - _stripHeight; x < right; x += step)
        {
            double from = Math.Max(x, left);
            double to = Math.Min(x + _stripHeight, right);
            if (to > from)
            {
                lines.Children.Add(new LineGeometry
                {
                    StartPoint = new Point(from, _stripHeight - (from - x)),
                    EndPoint = new Point(to, _stripHeight - (to - x)),
                });
            }
        }

        lines.Children.Add(new RectangleGeometry { Rect = new Rect(left, 0.75d, right - left, _stripHeight - 1.5d) });
        ShiftCanvas.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Data = lines,
            Stroke = SelectionBar.Fill,
            StrokeThickness = 1.5d,
        });
    }

    private void RefreshPlayhead()
    {
        if (_clip is not { } clip || TrackWidth <= 0d)
        {
            return;
        }

        PlayheadText.Text = TimeCode.Format(clip.Playhead);
        double x = clip.Viewport.ToX(clip.Playhead, TrackWidth);
        double startX = clip.Viewport.ToX(clip.Selection.Start, TrackWidth);
        double endX = clip.Viewport.ToX(clip.Selection.End, TrackWidth);
        PlayheadCanvas.Visibility = x > -0.6d && x < TrackWidth + 0.6d ? Visibility.Visible : Visibility.Collapsed;

        // На границе линия стоит с внутренней стороны фрагмента и не закрывает ручку.
        double left = Math.Abs(x - startX) < 1.5d
            ? startX
            : Math.Abs(x - endX) < 1.5d
                ? endX - 2d
                : x - 1d;
        Canvas.SetLeft(PlayheadCanvas, left);
        RefreshMinimap();
    }

    private void RefreshHint()
    {
        if (_clip is not { } clip || _workspace is null)
        {
            return;
        }

        bool showsMinimap = clip.Viewport.IsZoomed && _workspace.Note is null;
        Minimap.Visibility = showsMinimap ? Visibility.Visible : Visibility.Collapsed;
        HintText.Visibility = showsMinimap ? Visibility.Collapsed : Visibility.Visible;
        HintText.Text = _workspace.Note ?? Loc.T(clip.AreFramesLoading ? "HintLoading" : "HintDefault");
        RefreshMinimap();
    }

    private void RefreshMinimap()
    {
        if (_clip is not { } clip || Minimap.Visibility is Visibility.Collapsed || Minimap.ActualWidth <= 0d)
        {
            return;
        }

        double pixelsPerSecond = Minimap.ActualWidth / clip.Duration;
        Canvas.SetLeft(MinimapSelection, clip.Selection.Start * pixelsPerSecond);
        MinimapSelection.Width = Math.Max(2d, clip.Selection.Length * pixelsPerSecond);
        Canvas.SetLeft(MinimapPlayhead, clip.Playhead * pixelsPerSecond);
        MinimapFrame.Width = Math.Max(8d, clip.Viewport.Length * pixelsPerSecond);
        Canvas.SetLeft(
            MinimapFrame,
            Math.Min(clip.Viewport.Start * pixelsPerSecond, Minimap.ActualWidth - MinimapFrame.Width));
    }

    private void RefreshPlaybackButtons()
    {
        if (_playback is null || _workspace is null)
        {
            return;
        }

        PlayIcon.Data = (string)Application.Current.Resources[_playback.IsPlaying ? "IconPause" : "IconPlay"];
        Describe(PlayButton, Loc.T(_playback.IsPlaying ? "Pause" : "Play"), _playKey);
        MuteIcon.Data = (string)Application.Current.Resources[_workspace.IsMuted ? "IconMute" : "IconSound"];
        string muteName = Loc.T(_workspace.IsMuted ? "Unmute" : "Mute");
        AutomationProperties.SetName(MuteButton, muteName);
        ToolTipService.SetToolTip(MuteButton, muteName);
        SnappingButton.IsChecked = _workspace.IsSnappingEnabled;
    }

    private void OnSurfacePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Track);
        if (_clip is not { } clip || !point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        FocusReleased?.Invoke(this, EventArgs.Empty);
        TimelineTarget target = ResolveTarget(point.Position);
        if (target is TimelineTarget.None)
        {
            return;
        }

        double x = point.Position.X;
        _drag = target;
        _dragStartSelection = clip.Selection;
        _dragOffset = target switch
        {
            TimelineTarget.Start or TimelineTarget.Selection => x - clip.Viewport.ToX(clip.Selection.Start, TrackWidth),
            TimelineTarget.End => x - clip.Viewport.ToX(clip.Selection.End, TrackWidth),
            _ => point.Position.Y < RulerHeight
                ? TimelineHitTest.GetPlayheadOffset(x, clip.Viewport.ToX(clip.Playhead, TrackWidth))
                : 0d,
        };
        Surface.CapturePointer(e.Pointer);
        _playback?.Stop();
        RefreshHandles();
        _dragX = x;
        if (target is TimelineTarget.Playhead)
        {
            ContinueDrag(scrolls: false);
        }
        else if (target is TimelineTarget.Start or TimelineTarget.End)
        {
            ShowEdgeFrame();
            RefreshSelection();
        }

        DragChanged?.Invoke(this, _drag);
        _autoScrollTimer.Start();
        e.Handled = true;
    }

    private void OnSurfacePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Track);
        if (_drag is TimelineTarget.None)
        {
            SetHover(_clip is null ? TimelineTarget.None : ResolveTarget(point.Position), point.Position.Y < RulerHeight);
            return;
        }

        _dragX = point.Position.X;
        _dragIgnoresSnapping = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Menu);
        ContinueDrag(scrolls: false);
        e.Handled = true;
    }

    private void OnSurfacePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        // При быстром рывке последнее движение может не дойти, а точка отпускания известна всегда.
        double x = e.GetCurrentPoint(Track).Position.X;
        if (_drag is not TimelineTarget.None && x != _dragX)
        {
            _dragX = x;
            ContinueDrag(scrolls: false);
        }

        Surface.ReleasePointerCapture(e.Pointer);
        FinishDrag();
        e.Handled = true;
    }

    private void OnSurfacePointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        FinishDrag();
    }

    private void OnSurfacePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is TimelineTarget.None)
        {
            SetHover(TimelineTarget.None, isRuler: false);
        }
    }

    private TimelineTarget ResolveTarget(Point point)
    {
        if (point.Y < RulerHeight)
        {
            return TimelineTarget.Playhead;
        }

        double startX = _clip!.Viewport.ToX(_clip.Selection.Start, TrackWidth);
        double endX = _clip.Viewport.ToX(_clip.Selection.End, TrackWidth);
        TimelineTarget target = TimelineHitTest.ResolveStrip(point.X, startX, endX);
        bool isBar = point.Y >= RulerHeight + _stripHeight + WaveHeight;
        return !isBar || target is TimelineTarget.Start or TimelineTarget.End && (point.X < startX || point.X > endX)
            ? target
            : point.X >= startX && point.X <= endX
                ? TimelineTarget.Selection
                : TimelineTarget.None;
    }

    private void ContinueDrag(bool scrolls)
    {
        if (_clip is not { } clip || _drag is TimelineTarget.None)
        {
            return;
        }

        bool isOutside = _dragX < -4d || _dragX > TrackWidth + 4d;
        if (scrolls)
        {
            // Указатель стоит за краем: таймлайн продолжает ехать, пока его не вернут.
            if (!isOutside || !clip.Viewport.IsZoomed)
            {
                return;
            }

            double distance = _dragX < 0d ? _dragX : _dragX - TrackWidth;
            clip.Viewport = clip.Viewport.Scroll(
                Math.Clamp(distance / TrackWidth, -0.2d, 0.2d) * clip.Viewport.Length * 0.4d);
        }

        double seconds = clip.Viewport.ToSeconds(_dragX - _dragOffset, TrackWidth);
        switch (_drag)
        {
            case TimelineTarget.Playhead:
                _playback?.MoveTo(seconds);
                break;
            case TimelineTarget.Start:
                clip.Selection = clip.Selection with
                {
                    Start = TrimSelectionMath.ClampStart(SnapEdge(clip, seconds), clip.Selection.End, clip.Duration),
                };
                ShowEdgeFrame();
                break;
            case TimelineTarget.End:
                clip.Selection = clip.Selection with
                {
                    End = TrimSelectionMath.ClampEnd(SnapEdge(clip, seconds), clip.Selection.Start, clip.Duration),
                };
                ShowEdgeFrame();
                break;
            case TimelineTarget.Selection:
                (double start, double end) = TrimSelectionMath.Move(
                    TrimSelectionMath.SnapToFrame(seconds, clip.FramesPerSecond, clip.Duration),
                    _dragStartSelection.Length,
                    clip.Duration);
                clip.Selection = new TrimSelection(start, end);
                break;
        }
    }

    private SnapReason _snapReason;

    private double SnapEdge(ClipViewModel clip, double seconds)
    {
        double position = TrimSelectionMath.ClampPosition(seconds, clip.Duration);
        SnapResult result = _workspace is { IsSnappingEnabled: true } && !_dragIgnoresSnapping
            ? TimelineSnapping.Resolve(
                position,
                clip.Playhead,
                clip.Duration,
                clip.Keyframes ?? KeyframeIndex.Empty,
                clip.Viewport.PixelsPerSecond(TrackWidth),
                _workspace.IsLossless)
            : new SnapResult(position, SnapReason.None);
        _snapReason = result.Reason;
        return result.Reason is SnapReason.None
            ? TrimSelectionMath.SnapToFrame(position, clip.FramesPerSecond, clip.Duration)
            : result.Seconds;
    }

    private void ShowEdgeFrame()
    {
        if (_clip is { } clip)
        {
            _playback?.ShowFrame(_drag is TimelineTarget.Start
                ? clip.Selection.Start
                : Math.Max(clip.Selection.Start, clip.Selection.End - 1d / clip.FramesPerSecond));
        }
    }

    private void FinishDrag()
    {
        if (_drag is TimelineTarget.None)
        {
            return;
        }

        bool wasEdge = _drag is TimelineTarget.Start or TimelineTarget.End;
        _autoScrollTimer.Stop();
        _drag = TimelineTarget.None;
        _snapReason = SnapReason.None;
        _dragIgnoresSnapping = false;
        if (_clip is { } clip)
        {
            clip.History.Record(_dragStartSelection, clip.Selection);
        }

        if (wasEdge)
        {
            _playback?.ShowPlayhead();
        }

        RefreshHandles();
        RefreshSelection();
        DragChanged?.Invoke(this, TimelineTarget.None);
    }

    private void CancelDrag()
    {
        if (_drag is not TimelineTarget.None)
        {
            Surface.ReleasePointerCaptures();
            FinishDrag();
        }
    }

    private void SetHover(TimelineTarget target, bool isRuler)
    {
        _hover = target;
        RefreshHandles();
        InputSystemCursorShape? shape = target switch
        {
            TimelineTarget.Start or TimelineTarget.End => InputSystemCursorShape.SizeWestEast,
            TimelineTarget.Selection => InputSystemCursorShape.SizeAll,
            TimelineTarget.Playhead when isRuler => InputSystemCursorShape.Hand,
            _ => null,
        };
        ProtectedCursor = shape is { } value ? InputSystemCursor.Create(value) : null;
    }

    private void RefreshHandles()
    {
        TimelineTarget active = _drag is TimelineTarget.None ? _hover : _drag;
        StartHandle.SetActive(active is TimelineTarget.Start || StartHandle.FocusState is FocusState.Keyboard);
        EndHandle.SetActive(active is TimelineTarget.End || EndHandle.FocusState is FocusState.Keyboard);
    }

    private void RefreshDragTip(double startX, double endX)
    {
        const double tipWidth = 152d;
        const double roomNeeded = 176d;
        if (_clip is not { } clip || _drag is not (TimelineTarget.Start or TimelineTarget.End))
        {
            DragTip.Visibility = Visibility.Collapsed;
            return;
        }

        bool isStart = _drag is TimelineTarget.Start;
        double left = isStart
            ? startX > roomNeeded ? startX - tipWidth - 28d : startX + 8d
            : TrackWidth - endX > roomNeeded ? endX + 28d : endX - tipWidth - 8d;
        Canvas.SetLeft(DragTip, left);
        DragTipTime.Text = TimeCode.Format(isStart ? clip.Selection.Start : clip.Selection.End);
        DragTipLength.Text = Loc.F("TipLength", TimeCode.Format(clip.Selection.Length));
        DragTipSnap.Text = _snapReason switch
        {
            SnapReason.Playhead => Loc.T("SnapPlayhead"),
            SnapReason.Keyframe => Loc.T("SnapKeyframe"),
            SnapReason.FileStart => Loc.T("SnapFileStart"),
            SnapReason.FileEnd => Loc.T("SnapFileEnd"),
            _ => string.Empty,
        };
        DragTipSnap.Visibility = _snapReason is SnapReason.None ? Visibility.Collapsed : Visibility.Visible;
        DragTip.Visibility = Visibility.Visible;
    }

    private void OnWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (_clip is not { } clip || TrackWidth <= 0d)
        {
            return;
        }

        PointerPoint point = e.GetCurrentPoint(Track);
        int delta = point.Properties.MouseWheelDelta;
        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            clip.Viewport = clip.Viewport.Zoom(
                Math.Exp(-delta * 0.0022d),
                Math.Clamp(point.Position.X, 0d, TrackWidth),
                TrackWidth);
        }
        else if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) || point.Properties.IsHorizontalMouseWheel)
        {
            int direction = point.Properties.IsHorizontalMouseWheel ? delta : -delta;
            clip.Viewport = clip.Viewport.Scroll(clip.Viewport.Length * direction / 900d);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private void ZoomAround(double factor)
    {
        if (_clip is { } clip && TrackWidth > 0d)
        {
            double x = clip.Viewport.ToX(clip.Playhead, TrackWidth);
            clip.Viewport = clip.Viewport.Zoom(
                factor,
                x >= 0d && x <= TrackWidth ? x : TrackWidth / 2d,
                TrackWidth);
        }
    }

    private void OnMinimapPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _isMinimapDragged = Minimap.CapturePointer(e.Pointer);
        MoveViewport(e);
    }

    private void OnMinimapPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_isMinimapDragged)
        {
            MoveViewport(e);
        }
    }

    private void OnMinimapPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _isMinimapDragged = false;
        Minimap.ReleasePointerCapture(e.Pointer);
    }

    private void OnMinimapSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RefreshMinimap();
    }

    private void MoveViewport(PointerRoutedEventArgs e)
    {
        if (_clip is { } clip && Minimap.ActualWidth > 0d)
        {
            double center = e.GetCurrentPoint(Minimap).Position.X / Minimap.ActualWidth * clip.Duration;
            double half = clip.Viewport.Length / 2d;
            clip.Viewport = clip.Viewport.Show(center - half, center + half);
        }
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => _playback?.Toggle();

    private void OnFrameBackClick(object sender, RoutedEventArgs e) => _playback?.StepFrames(-1);

    private void OnFrameForwardClick(object sender, RoutedEventArgs e) => _playback?.StepFrames(1);

    private void OnSetStartClick(object sender, RoutedEventArgs e) => SetStartHere();

    private void OnSetEndClick(object sender, RoutedEventArgs e) => SetEndHere();

    private void OnZoomInClick(object sender, RoutedEventArgs e) => ZoomIn();

    private void OnZoomOutClick(object sender, RoutedEventArgs e) => ZoomOut();

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
        {
            _workspace.IsMuted = !_workspace.IsMuted;
        }
    }

    private void OnSnappingClick(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
        {
            _workspace.IsSnappingEnabled = SnappingButton.IsChecked is true;
        }
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (_clip is { } clip)
        {
            clip.Commit(new TrimSelection(0d, clip.Duration));
            clip.Viewport = TimelineViewport.Whole(clip.Duration);
        }
    }

    private void OnWholeFileClick(object sender, RoutedEventArgs e)
    {
        if (_clip is { } clip)
        {
            clip.Viewport = TimelineViewport.Whole(clip.Duration);
        }
    }

    private void OnHandleFocusChanged(object sender, RoutedEventArgs e) => RefreshHandles();

    private void OnHandleValueRequested(object? sender, double seconds)
    {
        if (sender is TrimHandle handle)
        {
            MoveEdge(handle, seconds);
        }
    }

    private void MoveEdge(TrimHandle handle, double seconds)
    {
        if (_clip is not { } clip)
        {
            return;
        }

        double position = TrimSelectionMath.SnapToFrame(seconds, clip.FramesPerSecond, clip.Duration);
        TrimSelection selection = clip.Selection;
        clip.Commit(handle.IsEnd
            ? selection with { End = TrimSelectionMath.ClampEnd(position, selection.Start, clip.Duration) }
            : selection with { Start = TrimSelectionMath.ClampStart(position, selection.End, clip.Duration) });
    }

    private void OnFieldGotFocus(object sender, RoutedEventArgs e)
    {
        _isEditingField = true;
        ((TextBox)sender).SelectAll();
    }

    private void OnFieldLostFocus(object sender, RoutedEventArgs e)
    {
        // Уход из поля применяет верное значение и молча отменяет неверное.
        ApplyField((TextBox)sender, reportsErrors: false);
        _isEditingField = false;
        RefreshSelection();
    }

    private void OnFieldKeyDown(object sender, KeyRoutedEventArgs e)
    {
        TextBox box = (TextBox)sender;
        switch (e.Key)
        {
            case VirtualKey.Enter:
                if (ApplyField(box, reportsErrors: true))
                {
                    FocusReleased?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    box.SelectAll();
                }

                e.Handled = true;
                break;
            case VirtualKey.Escape:
                _isEditingField = false;
                RefreshSelection();
                FocusReleased?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    private bool ApplyField(TextBox box, bool reportsErrors)
    {
        if (_clip is not { } clip)
        {
            return false;
        }

        TimeFieldResult result = TimeFieldEditor.Apply(
            Enum.Parse<TimeField>((string)box.Tag),
            box.Text,
            clip.Selection,
            clip.Duration);
        if (result.Error is not TimeFieldError.None)
        {
            if (reportsErrors)
            {
                _workspace?.ShowNote(result.Error switch
                {
                    TimeFieldError.InvalidFormat => Loc.T("HintBadTime"),
                    TimeFieldError.StartAfterEnd => Loc.T("HintStartAfterEnd"),
                    _ => Loc.T("HintTooShort"),
                });
            }

            return false;
        }

        if (result.WasLimited)
        {
            _workspace?.ShowNote(Loc.F("HintFileEnd", TimeCode.Format(clip.Duration)));
        }

        _isEditingField = false;
        clip.Commit(result.Selection);
        RefreshSelection();
        return true;
    }
}

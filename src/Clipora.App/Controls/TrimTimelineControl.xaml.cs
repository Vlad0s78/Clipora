using System.Collections;
using System.Collections.Specialized;
using Clipora.Core.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Core;

namespace Clipora.App.Controls;

public sealed partial class TrimTimelineControl : UserControl
{
    private const double HandleWidth = 14d;
    private const double ThumbnailTargetWidth = 120d;
    private const int ThumbnailDecodeWidth = 320;
    private const int MinimumThumbnailSlots = 8;
    private const int MaximumThumbnailSlots = 12;
    private const int MinorTicksPerMajorTick = 5;
    private const double RulerTargetMajorSpacing = 112d;
    private const double RulerLabelWidth = 64d;
    private const double PlayheadLineWidth = 2d;
    private const double PlayheadKnobWidth = 14d;
    private const double PlayheadKnobHeight = 16d;
    private static readonly TimeSpan RulerRedrawDelay = TimeSpan.FromMilliseconds(80);
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _rulerRedrawTimer;
    private TimelineTarget _dragTarget;
    private TimelineTarget _hoverTarget;
    private INotifyCollectionChanged? _observedItems;
    private bool _isControlLoaded;
    private int _renderedThumbnailSlotCount = -1;
    private double _dragOffsetX;
    private double _displayStart;
    private double _displayEnd;
    private double _displayPlayhead;

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(TrimTimelineControl),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty DurationSecondsProperty = DependencyProperty.Register(
        nameof(DurationSeconds),
        typeof(double),
        typeof(TrimTimelineControl),
        new PropertyMetadata(0d, OnDurationValueChanged));

    public static readonly DependencyProperty SelectionStartSecondsProperty = DependencyProperty.Register(
        nameof(SelectionStartSeconds),
        typeof(double),
        typeof(TrimTimelineControl),
        new PropertyMetadata(0d, OnTimelineValueChanged));

    public static readonly DependencyProperty SelectionEndSecondsProperty = DependencyProperty.Register(
        nameof(SelectionEndSeconds),
        typeof(double),
        typeof(TrimTimelineControl),
        new PropertyMetadata(0d, OnTimelineValueChanged));

    public static readonly DependencyProperty PlayheadSecondsProperty = DependencyProperty.Register(
        nameof(PlayheadSeconds),
        typeof(double),
        typeof(TrimTimelineControl),
        new PropertyMetadata(0d, OnPlayheadValueChanged));

    public TrimTimelineControl()
    {
        InitializeComponent();
        SizeChanged += OnSizeChanged;
    }

    public event EventHandler<TrimSelectionChangedEventArgs>? SelectionChanged;

    public event EventHandler<TrimSeekRequestedEventArgs>? SeekRequested;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public double DurationSeconds
    {
        get => (double)GetValue(DurationSecondsProperty);
        set => SetValue(DurationSecondsProperty, value);
    }

    public double SelectionStartSeconds
    {
        get => (double)GetValue(SelectionStartSecondsProperty);
        set => SetValue(SelectionStartSecondsProperty, value);
    }

    public double SelectionEndSeconds
    {
        get => (double)GetValue(SelectionEndSecondsProperty);
        set => SetValue(SelectionEndSecondsProperty, value);
    }

    public double PlayheadSeconds
    {
        get => (double)GetValue(PlayheadSecondsProperty);
        set => SetValue(PlayheadSecondsProperty, value);
    }

    private static void OnItemsSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TrimTimelineControl control = (TrimTimelineControl)sender;
        control.ObserveItemsSource();
        control.RefreshThumbnails();
    }

    private static void OnTimelineValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TrimTimelineControl control = (TrimTimelineControl)sender;
        control.SynchronizeDisplayValues();
        control.RefreshTimeline();
    }

    // Во время воспроизведения меняется только плейхед, поэтому остальные элементы не трогаются.
    private static void OnPlayheadValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TrimTimelineControl control = (TrimTimelineControl)sender;
        if (control._dragTarget is TimelineTarget.Playhead)
        {
            return;
        }

        control._displayPlayhead = TrimSelectionMath.ClampPosition(control.PlayheadSeconds, control.DurationSeconds);
        control.RefreshPlayhead();
    }

    private static void OnDurationValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TrimTimelineControl control = (TrimTimelineControl)sender;
        control.SynchronizeDisplayValues();
        control.RefreshRuler();
        control.RefreshTimeline();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _isControlLoaded = true;
        ObserveItemsSource();
        SynchronizeDisplayValues();
        RefreshThumbnails();
        RefreshRuler();
        RefreshTimeline();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _isControlLoaded = false;
        _rulerRedrawTimer?.Stop();
        StopObservingItemsSource();
    }

    private void ObserveItemsSource()
    {
        StopObservingItemsSource();
        if (!_isControlLoaded || ItemsSource is not INotifyCollectionChanged collection)
        {
            return;
        }

        _observedItems = collection;
        _observedItems.CollectionChanged += OnItemsCollectionChanged;
    }

    private void StopObservingItemsSource()
    {
        if (_observedItems is null)
        {
            return;
        }

        _observedItems.CollectionChanged -= OnItemsCollectionChanged;
        _observedItems = null;
    }

    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (DispatcherQueue.HasThreadAccess)
        {
            RefreshThumbnails();
        }
        else
        {
            DispatcherQueue.TryEnqueue(RefreshThumbnails);
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        RefreshThumbnailsForSize();
        ScheduleRulerRedraw();
        RefreshTimeline();
    }

    // Линейка состоит из десятков элементов, поэтому при изменении размера она перестраивается
    // не на каждый кадр перетаскивания, а один раз после паузы.
    private void ScheduleRulerRedraw()
    {
        if (_rulerRedrawTimer is null)
        {
            _rulerRedrawTimer = DispatcherQueue.CreateTimer();
            _rulerRedrawTimer.Interval = RulerRedrawDelay;
            _rulerRedrawTimer.IsRepeating = false;
            _rulerRedrawTimer.Tick += OnRulerRedrawTick;
        }

        _rulerRedrawTimer.Stop();
        _rulerRedrawTimer.Start();
    }

    private void OnRulerRedrawTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args)
    {
        RefreshRuler();
    }

    private void SynchronizeDisplayValues()
    {
        (double start, double end) = TrimSelectionMath.Normalize(
            SelectionStartSeconds,
            SelectionEndSeconds,
            DurationSeconds);
        _displayStart = start;
        _displayEnd = end;
        if (_dragTarget is not TimelineTarget.Playhead)
        {
            _displayPlayhead = TrimSelectionMath.ClampPosition(PlayheadSeconds, DurationSeconds);
        }
    }

    private void RefreshThumbnails()
    {
        RenderThumbnails(force: true);
    }

    private void RefreshThumbnailsForSize()
    {
        RenderThumbnails(force: false);
    }

    private void RenderThumbnails(bool force)
    {
        if (ThumbnailGrid is null)
        {
            return;
        }

        List<ThumbnailFrame> frames = ItemsSource?
            .OfType<ThumbnailFrame>()
            .OrderBy(static frame => frame.Timestamp)
            .ToList() ?? [];

        double availableWidth = Math.Max(ThumbnailGrid.ActualWidth, ActualWidth);
        int slotCount = CalculateThumbnailSlotCount(availableWidth, frames.Count);
        if (!force && slotCount == _renderedThumbnailSlotCount)
        {
            return;
        }

        _renderedThumbnailSlotCount = slotCount;
        ThumbnailGrid.ColumnDefinitions.Clear();
        ThumbnailGrid.Children.Clear();

        IReadOnlyList<ThumbnailFrame> displayedFrames = SampleFrames(frames, slotCount);
        int columnCount = displayedFrames.Count > 0 ? displayedFrames.Count : slotCount;
        for (int index = 0; index < columnCount; index++)
        {
            ThumbnailGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Кисть обрезает кадр по центру; элемент Image в узкой ячейке показывал бы только его левый край.
            Microsoft.UI.Xaml.Media.Brush background = displayedFrames.Count > 0
                ? new Microsoft.UI.Xaml.Media.ImageBrush
                {
                    ImageSource = new BitmapImage(new Uri(displayedFrames[index].ImagePath))
                    {
                        DecodePixelWidth = ThumbnailDecodeWidth,
                        DecodePixelType = DecodePixelType.Physical
                    },
                    Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill
                }
                : new Microsoft.UI.Xaml.Media.SolidColorBrush(index % 2 == 0
                    ? Windows.UI.Color.FromArgb(255, 25, 35, 60)
                    : Windows.UI.Color.FromArgb(255, 20, 29, 51));

            var tile = new Border
            {
                Background = background,
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CliporaBorderBrush"],
                BorderThickness = index < columnCount - 1 ? new Thickness(0d, 0d, 1d, 0d) : new Thickness(0d)
            };
            Grid.SetColumn(tile, index);
            ThumbnailGrid.Children.Add(tile);
        }
    }

    private static int CalculateThumbnailSlotCount(double width, int frameCount)
    {
        int target = Math.Clamp(
            (int)Math.Round(Math.Max(0d, width) / ThumbnailTargetWidth, MidpointRounding.AwayFromZero),
            MinimumThumbnailSlots,
            MaximumThumbnailSlots);
        return frameCount > 0 ? Math.Min(frameCount, target) : target;
    }

    private static IReadOnlyList<ThumbnailFrame> SampleFrames(IReadOnlyList<ThumbnailFrame> frames, int slotCount)
    {
        if (frames.Count <= slotCount)
        {
            return frames;
        }

        var sampledFrames = new List<ThumbnailFrame>(slotCount);
        for (int index = 0; index < slotCount; index++)
        {
            int frameIndex = (int)Math.Round(
                index * (frames.Count - 1d) / (slotCount - 1d),
                MidpointRounding.AwayFromZero);
            sampledFrames.Add(frames[frameIndex]);
        }

        return sampledFrames;
    }

    private void RefreshRuler()
    {
        if (RulerCanvas is null)
        {
            return;
        }

        RulerCanvas.Children.Clear();
        double width = RulerCanvas.ActualWidth;
        double height = RulerCanvas.ActualHeight;
        if (width <= 0d || height <= 0d)
        {
            return;
        }

        var rulerBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CliporaSecondaryBrush"];
        var baseline = new Rectangle
        {
            Width = GetTrackWidth(width),
            Height = 1d,
            Fill = rulerBrush,
            Opacity = 0.38d
        };
        Canvas.SetLeft(baseline, HandleWidth);
        Canvas.SetTop(baseline, height - baseline.Height);
        RulerCanvas.Children.Add(baseline);

        double duration = double.IsFinite(DurationSeconds) && DurationSeconds > 0d
            ? DurationSeconds
            : 0d;
        if (duration <= 0d)
        {
            AddRulerTick(HandleWidth, height, isMajor: true, rulerBrush);
            AddRulerLabel(TimelineRuler.FormatLabel(0d, 1d), HandleWidth, width, rulerBrush);
            return;
        }

        double majorInterval = TimelineRuler.ChooseInterval(
            duration,
            Math.Clamp(width / RulerTargetMajorSpacing, 4d, 12d));
        double minorInterval = majorInterval / MinorTicksPerMajorTick;
        int lastMinorIndex = (int)Math.Floor(duration / minorInterval + 0.0000001d);
        double lastTickSeconds = 0d;
        double lastLabelX = double.NegativeInfinity;

        for (int index = 0; index <= lastMinorIndex; index++)
        {
            double seconds = index * minorInterval;
            double x = SecondsToX(seconds, width);
            bool isMajor = index % MinorTicksPerMajorTick == 0;
            AddRulerTick(x, height, isMajor, rulerBrush);
            if (isMajor)
            {
                AddRulerLabel(TimelineRuler.FormatLabel(seconds, majorInterval), x, width, rulerBrush);
                lastLabelX = x;
            }

            lastTickSeconds = seconds;
        }

        if (duration - lastTickSeconds > 0.000001d)
        {
            double endX = SecondsToX(duration, width);
            AddRulerTick(endX, height, isMajor: true, rulerBrush);
            if (endX - lastLabelX >= 56d)
            {
                AddRulerLabel(TimelineRuler.FormatLabel(duration, majorInterval), endX, width, rulerBrush);
            }
        }
    }

    private void AddRulerTick(
        double x,
        double rulerHeight,
        bool isMajor,
        Microsoft.UI.Xaml.Media.Brush brush)
    {
        double tickHeight = isMajor ? 10d : 5d;
        var tick = new Rectangle
        {
            Width = isMajor ? 1.5d : 1d,
            Height = tickHeight,
            Fill = brush,
            Opacity = isMajor ? 0.82d : 0.46d
        };
        Canvas.SetLeft(tick, Math.Clamp(x - tick.Width / 2d, 0d, Math.Max(0d, RulerCanvas.ActualWidth - tick.Width)));
        Canvas.SetTop(tick, Math.Max(0d, rulerHeight - tickHeight));
        RulerCanvas.Children.Add(tick);
    }

    private void AddRulerLabel(
        string text,
        double x,
        double rulerWidth,
        Microsoft.UI.Xaml.Media.Brush brush)
    {
        bool isFirst = x <= HandleWidth + 0.5d;
        bool isLast = x >= rulerWidth - HandleWidth - 0.5d;
        var label = new TextBlock
        {
            Width = RulerLabelWidth,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 10.5d,
            Foreground = brush,
            Opacity = 0.96d,
            Text = text,
            TextAlignment = isFirst
                ? TextAlignment.Left
                : isLast
                    ? TextAlignment.Right
                    : TextAlignment.Center
        };
        double left = isFirst
            ? HandleWidth
            : isLast
                ? Math.Max(0d, rulerWidth - HandleWidth - RulerLabelWidth)
                : Math.Clamp(x - RulerLabelWidth / 2d, 0d, Math.Max(0d, rulerWidth - RulerLabelWidth));
        Canvas.SetLeft(label, left);
        Canvas.SetTop(label, 0d);
        RulerCanvas.Children.Add(label);
    }

    private void RefreshTimeline()
    {
        if (InteractionSurface is null)
        {
            return;
        }

        // Скрытый слой сообщает нулевой размер, поэтому размеры берутся у поверхности, которая видна всегда.
        double width = InteractionSurface.ActualWidth;
        double height = ThumbnailGrid.ActualHeight;
        if (width <= 0d || height <= 0d)
        {
            return;
        }

        bool hasDuration = HasDuration();
        OverlayCanvas.Visibility = hasDuration ? Visibility.Visible : Visibility.Collapsed;
        PlayheadCanvas.Visibility = OverlayCanvas.Visibility;
        if (!hasDuration)
        {
            return;
        }

        double startX = SecondsToX(_displayStart, width);
        double endX = SecondsToX(_displayEnd, width);

        StartShade.Height = height;
        EndShade.Height = height;
        SelectionBorder.Height = height;
        StartHandle.Height = height;
        EndHandle.Height = height;

        StartShade.Width = Math.Max(0d, startX - HandleWidth);
        Canvas.SetLeft(StartShade, HandleWidth);
        EndShade.Width = Math.Max(0d, width - HandleWidth - endX);
        Canvas.SetLeft(EndShade, endX);
        SelectionBorder.Width = Math.Max(0d, endX - startX);
        Canvas.SetLeft(SelectionBorder, startX);
        Canvas.SetLeft(StartHandle, startX - HandleWidth);
        Canvas.SetLeft(EndHandle, endX);
        RefreshPlayhead();
    }

    private void RefreshPlayhead()
    {
        if (InteractionSurface is null || !HasDuration())
        {
            return;
        }

        double width = InteractionSurface.ActualWidth;
        double height = InteractionSurface.ActualHeight;
        if (width <= 0d || height <= 0d)
        {
            return;
        }

        double x = SecondsToX(_displayPlayhead, width);
        double knobTop = Math.Max(0d, RulerCanvas.ActualHeight - PlayheadKnobHeight);
        Playhead.Height = Math.Max(0d, height - knobTop);
        Canvas.SetTop(Playhead, knobTop);
        Canvas.SetLeft(Playhead, x - PlayheadLineWidth / 2d);
        Canvas.SetTop(PlayheadKnob, knobTop);
        Canvas.SetLeft(PlayheadKnob, x - PlayheadKnobWidth / 2d);
    }

    private bool HasDuration()
    {
        return double.IsFinite(DurationSeconds) && DurationSeconds > 0d;
    }

    private TimelineTarget ResolveTarget(Point point)
    {
        double width = InteractionSurface.ActualWidth;
        return TimelineHitTest.Resolve(
            point.X,
            isOverRuler: point.Y < RulerCanvas.ActualHeight,
            SecondsToX(_displayStart, width),
            SecondsToX(_displayEnd, width),
            SecondsToX(_displayPlayhead, width));
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!HasDuration())
        {
            return;
        }

        Focus(FocusState.Pointer);
        Point point = e.GetCurrentPoint(InteractionSurface).Position;
        double width = InteractionSurface.ActualWidth;
        _dragTarget = ResolveTarget(point);

        // Смещение сохраняется, чтобы схваченный элемент не прыгал под курсор.
        double playheadX = SecondsToX(_displayPlayhead, width);
        _dragOffsetX = _dragTarget switch
        {
            TimelineTarget.Start => point.X - SecondsToX(_displayStart, width),
            TimelineTarget.End => point.X - SecondsToX(_displayEnd, width),
            _ => TimelineHitTest.IsNearPlayhead(point.X, playheadX) ? point.X - playheadX : 0d,
        };

        InteractionSurface.CapturePointer(e.Pointer);
        if (_dragTarget is TimelineTarget.Playhead)
        {
            ApplyPointerPosition(point.X);
        }

        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        Point point = e.GetCurrentPoint(InteractionSurface).Position;
        if (_dragTarget is TimelineTarget.None)
        {
            UpdateCursor(HasDuration() ? ResolveTarget(point) : TimelineTarget.None);
            return;
        }

        ApplyPointerPosition(point.X);
        e.Handled = true;
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        ApplyPointerPosition(e.GetCurrentPoint(InteractionSurface).Position.X);
        InteractionSurface.ReleasePointerCapture(e.Pointer);
        EndDrag();
        e.Handled = true;
    }

    private void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        EndDrag();
        e.Handled = true;
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        EndDrag();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_dragTarget is TimelineTarget.None)
        {
            UpdateCursor(TimelineTarget.None);
        }
    }

    private void EndDrag()
    {
        _dragTarget = TimelineTarget.None;
        _dragOffsetX = 0d;
    }

    private void UpdateCursor(TimelineTarget target)
    {
        if (target == _hoverTarget)
        {
            return;
        }

        _hoverTarget = target;
        ProtectedCursor = target is TimelineTarget.Start or TimelineTarget.End
            ? InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast)
            : null;
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        double step = Math.Clamp(DurationSeconds / 1000d, 0.1d, 1d);
        switch (e.Key)
        {
            case VirtualKey.Left:
                MoveWithKeyboard(-step);
                e.Handled = true;
                break;
            case VirtualKey.Right:
                MoveWithKeyboard(step);
                e.Handled = true;
                break;
            case VirtualKey.Home:
                SetPlayhead(_displayStart);
                e.Handled = true;
                break;
            case VirtualKey.End:
                SetPlayhead(_displayEnd);
                e.Handled = true;
                break;
        }
    }

    private void MoveWithKeyboard(double delta)
    {
        bool controlDown = IsKeyDown(VirtualKey.Control);
        bool shiftDown = IsKeyDown(VirtualKey.Shift);
        if (controlDown)
        {
            _displayStart = TrimSelectionMath.ClampStart(
                _displayStart + delta,
                _displayEnd,
                DurationSeconds);
            SelectionChanged?.Invoke(this, new TrimSelectionChangedEventArgs(_displayStart, _displayEnd));
            RefreshTimeline();
            return;
        }

        if (shiftDown)
        {
            _displayEnd = TrimSelectionMath.ClampEnd(
                _displayEnd + delta,
                _displayStart,
                DurationSeconds);
            SelectionChanged?.Invoke(this, new TrimSelectionChangedEventArgs(_displayStart, _displayEnd));
            RefreshTimeline();
            return;
        }

        SetPlayhead(_displayPlayhead + delta);
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        return (InputKeyboardSource.GetKeyStateForCurrentThread(key) & CoreVirtualKeyStates.Down) != 0;
    }

    private void ApplyPointerPosition(double pointerX)
    {
        double x = pointerX - _dragOffsetX;
        double seconds = XToSeconds(x, InteractionSurface.ActualWidth);
        switch (_dragTarget)
        {
            case TimelineTarget.Start:
                _displayStart = TrimSelectionMath.ClampStart(seconds, _displayEnd, DurationSeconds);
                SelectionChanged?.Invoke(this, new TrimSelectionChangedEventArgs(_displayStart, _displayEnd));
                RefreshTimeline();
                break;
            case TimelineTarget.End:
                _displayEnd = TrimSelectionMath.ClampEnd(seconds, _displayStart, DurationSeconds);
                SelectionChanged?.Invoke(this, new TrimSelectionChangedEventArgs(_displayStart, _displayEnd));
                RefreshTimeline();
                break;
            case TimelineTarget.Playhead:
                SetPlayhead(seconds);
                break;
        }
    }

    private void SetPlayhead(double seconds)
    {
        _displayPlayhead = TrimSelectionMath.ClampPosition(seconds, DurationSeconds);
        SeekRequested?.Invoke(this, new TrimSeekRequestedEventArgs(_displayPlayhead));
        RefreshPlayhead();
    }

    private static double GetTrackWidth(double width)
    {
        return Math.Max(0d, width - HandleWidth * 2d);
    }

    private double SecondsToX(double seconds, double width)
    {
        return HasDuration()
            ? HandleWidth + Math.Clamp(seconds / DurationSeconds, 0d, 1d) * GetTrackWidth(width)
            : HandleWidth;
    }

    private double XToSeconds(double x, double width)
    {
        double trackWidth = GetTrackWidth(width);
        return trackWidth <= 0d
            ? 0d
            : Math.Clamp((x - HandleWidth) / trackWidth * DurationSeconds, 0d, DurationSeconds);
    }
}

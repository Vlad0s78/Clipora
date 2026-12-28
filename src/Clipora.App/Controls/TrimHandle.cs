using Clipora.App.Localization;
using Clipora.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Foundation;

namespace Clipora.App.Controls;

/// <summary>
/// Губка у границы фрагмента. Прямая грань стоит точно на границе, внешняя скошена сверху.
/// Нажатия принимает таймлайн, а сама ручка отвечает за вид, фокус и экранного диктора.
/// </summary>
public sealed partial class TrimHandle : Control
{
    public const double HandleWidth = 10d;
    private const double ActiveScale = 1.2d;
    private const double BevelHeight = 32d;
    private const double BevelShare = 0.56d;
    private static readonly Duration GripDuration = new(TimeSpan.FromMilliseconds(140));

    public static readonly DependencyProperty IsEndProperty = DependencyProperty.Register(
        nameof(IsEnd),
        typeof(bool),
        typeof(TrimHandle),
        new PropertyMetadata(false));

    private Path? _shape;
    private Rectangle? _mark;
    private ScaleTransform? _scale;
    private bool _isActive;

    public TrimHandle()
    {
        DefaultStyleKey = typeof(TrimHandle);
        SizeChanged += (_, _) => UpdateShape();
    }

    /// <summary>
    /// Диктор или программа управления задали новое время границы.
    /// </summary>
    public event EventHandler<double>? ValueRequested;

    public bool IsEnd
    {
        get => (bool)GetValue(IsEndProperty);
        set => SetValue(IsEndProperty, value);
    }

    internal double Seconds { get; private set; }

    internal double MaximumSeconds { get; private set; }

    internal void Describe(double seconds, double duration)
    {
        if (seconds == Seconds && duration == MaximumSeconds)
        {
            return;
        }

        Seconds = seconds;
        MaximumSeconds = duration;
        AutomationProperties.SetName(this, Loc.F(IsEnd ? "EndHandleName" : "StartHandleName", TimeCode.Format(seconds)));
    }

    internal void RequestValue(double seconds)
    {
        ValueRequested?.Invoke(this, seconds);
    }

    internal void SetActive(bool isActive)
    {
        if (_isActive == isActive)
        {
            return;
        }

        _isActive = isActive;
        UpdateState(useTransitions: true);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _shape = GetTemplateChild("PART_Shape") as Path;
        _mark = GetTemplateChild("PART_Mark") as Rectangle;
        _scale = new ScaleTransform();
        if (_shape is not null)
        {
            _shape.RenderTransform = _scale;
        }

        UpdateShape();
        UpdateState(useTransitions: false);
    }

    protected override AutomationPeer OnCreateAutomationPeer()
    {
        return new TrimHandleAutomationPeer(this);
    }

    private void UpdateShape()
    {
        if (_shape is null || ActualHeight <= 0d)
        {
            return;
        }

        double bevel = HandleWidth * BevelShare;
        Point[] points = IsEnd
            ?
            [
                new Point(0d, 0d),
                new Point(HandleWidth - bevel, 0d),
                new Point(HandleWidth, BevelHeight),
                new Point(HandleWidth, ActualHeight),
                new Point(0d, ActualHeight),
            ]
            :
            [
                new Point(bevel, 0d),
                new Point(HandleWidth, 0d),
                new Point(HandleWidth, ActualHeight),
                new Point(0d, ActualHeight),
                new Point(0d, BevelHeight),
            ];
        PathFigure figure = new() { StartPoint = points[0], IsClosed = true };
        foreach (Point point in points.AsSpan(1))
        {
            figure.Segments.Add(new LineSegment { Point = point });
        }

        PathGeometry geometry = new();
        geometry.Figures.Add(figure);
        _shape.Data = geometry;
        if (_scale is not null)
        {
            // Ручка растёт наружу: прямая грань остаётся на границе.
            _scale.CenterX = IsEnd ? 0d : HandleWidth;
        }
    }

    private void UpdateState(bool useTransitions)
    {
        VisualStateManager.GoToState(this, _isActive ? "Active" : "Normal", useTransitions);
        if (_scale is null || _mark is null)
        {
            return;
        }

        double scale = _isActive ? ActiveScale : 1d;
        double markOpacity = _isActive ? 1d : 0d;
        if (!useTransitions || !Motion.IsEnabled)
        {
            _scale.ScaleX = scale;
            _mark.Opacity = markOpacity;
            return;
        }

        Storyboard storyboard = new();
        Animate(storyboard, _scale, nameof(ScaleTransform.ScaleX), scale);
        Animate(storyboard, _mark, nameof(Opacity), markOpacity);
        storyboard.Begin();
    }

    private static void Animate(Storyboard storyboard, DependencyObject target, string property, double value)
    {
        DoubleAnimation animation = new()
        {
            To = value,
            Duration = GripDuration,
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }
}

/// <summary>
/// Для диктора ручка — ползунок со временем границы.
/// </summary>
public sealed partial class TrimHandleAutomationPeer(TrimHandle owner)
    : FrameworkElementAutomationPeer(owner), IRangeValueProvider
{
    private TrimHandle Handle => (TrimHandle)Owner;

    public bool IsReadOnly => false;

    public double LargeChange => 1d;

    public double Maximum => Handle.MaximumSeconds;

    public double Minimum => 0d;

    public double SmallChange => 0.1d;

    public double Value => Handle.Seconds;

    public void SetValue(double value)
    {
        Handle.RequestValue(value);
    }

    protected override AutomationControlType GetAutomationControlTypeCore()
    {
        return AutomationControlType.Slider;
    }

    protected override string GetClassNameCore()
    {
        return nameof(TrimHandle);
    }

    protected override object GetPatternCore(PatternInterface patternInterface)
    {
        return patternInterface is PatternInterface.RangeValue ? this : base.GetPatternCore(patternInterface);
    }
}

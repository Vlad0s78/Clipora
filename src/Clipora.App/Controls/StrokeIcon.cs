using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Clipora.App.Controls;

/// <summary>
/// Контурная иконка на сетке 20 × 20. Цвет линии задаёт Foreground.
/// </summary>
public sealed partial class StrokeIcon : Control
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data),
        typeof(string),
        typeof(StrokeIcon),
        new PropertyMetadata(string.Empty, static (sender, _) => ((StrokeIcon)sender).ApplyData()));

    private Path? _path;

    public StrokeIcon()
    {
        DefaultStyleKey = typeof(StrokeIcon);
    }

    public string Data
    {
        get => (string)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _path = GetTemplateChild("PART_Path") as Path;
        ApplyData();
    }

    // Geometry нельзя использовать в двух местах сразу, поэтому каждая иконка разбирает контур сама.
    private void ApplyData()
    {
        if (_path is not null)
        {
            _path.Data = string.IsNullOrEmpty(Data)
                ? null
                : (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), Data);
        }
    }
}

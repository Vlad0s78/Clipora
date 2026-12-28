using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace Clipora.App.Controls;

/// <summary>
/// Системная настройка «Эффекты анимации»: если она выключена, всё меняется сразу.
/// </summary>
internal static class Motion
{
    private static readonly UISettings Settings = new();

    public static bool IsEnabled => Settings.AnimationsEnabled;

    /// <summary>
    /// Появление итога: 180 мс, со сдвигом на 4 вверх.
    /// </summary>
    public static void Rise(FrameworkElement element)
    {
        if (!IsEnabled)
        {
            return;
        }

        TranslateTransform transform = new();
        element.RenderTransform = transform;
        Storyboard storyboard = new();
        Add(storyboard, element, nameof(UIElement.Opacity), 0d, 1d);
        Add(storyboard, transform, nameof(TranslateTransform.Y), 4d, 0d);
        storyboard.Begin();
    }

    private static void Add(Storyboard storyboard, DependencyObject target, string property, double from, double to)
    {
        DoubleAnimation animation = new()
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(180),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        storyboard.Children.Add(animation);
    }
}

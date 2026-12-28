using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Clipora.App.Controls;

/// <summary>
/// Вкладки очереди: делят ширину поровну, но не шире 288 и не уже 160. Лишние прокручиваются.
/// </summary>
public sealed partial class TabsLayout : NonVirtualizingLayout
{
    private const double MaximumTabWidth = 288d;
    private const double MinimumTabWidth = 160d;
    private double _availableWidth;

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        // Внутри горизонтальной прокрутки ширина бесконечна, поэтому окно сообщает её отдельно.
        double width = GetTabWidth(context.Children.Count);
        double height = 0d;
        foreach (UIElement child in context.Children)
        {
            child.Measure(new Size(width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width * context.Children.Count, height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        double width = GetTabWidth(context.Children.Count);
        for (int index = 0; index < context.Children.Count; index++)
        {
            context.Children[index].Arrange(new Rect(index * width, 0d, width, finalSize.Height));
        }

        return finalSize;
    }

    internal void SetAvailableWidth(double width)
    {
        if (_availableWidth != width)
        {
            _availableWidth = width;
            InvalidateMeasure();
        }
    }

    private double GetTabWidth(int count)
    {
        return count == 0
            ? MaximumTabWidth
            : Math.Clamp(Math.Floor(_availableWidth / count), MinimumTabWidth, MaximumTabWidth);
    }
}

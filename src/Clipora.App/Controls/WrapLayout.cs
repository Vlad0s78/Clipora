using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Clipora.App.Controls;

/// <summary>
/// Ставит элементы в строку и переносит те, что не поместились.
/// </summary>
public sealed partial class WrapLayout : NonVirtualizingLayout
{
    public double ColumnSpacing { get; set; }

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        foreach (UIElement child in context.Children)
        {
            child.Measure(availableSize);
        }

        return Place(context, availableSize.Width, arranges: false);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        Place(context, finalSize.Width, arranges: true);
        return finalSize;
    }

    private Size Place(NonVirtualizingLayoutContext context, double width, bool arranges)
    {
        double x = 0d;
        double y = 0d;
        double rowHeight = 0d;
        double usedWidth = 0d;
        foreach (UIElement child in context.Children)
        {
            Size size = child.DesiredSize;
            if (x > 0d && x + size.Width > width)
            {
                x = 0d;
                y += rowHeight;
                rowHeight = 0d;
            }

            if (arranges)
            {
                child.Arrange(new Rect(new Point(x, y), size));
            }

            usedWidth = Math.Max(usedWidth, x + size.Width);
            rowHeight = Math.Max(rowHeight, size.Height);
            x += size.Width + ColumnSpacing;
        }

        return new Size(usedWidth, y + rowHeight);
    }
}

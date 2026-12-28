using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Shapes;

namespace Clipora.App.Controls;

/// <summary>
/// Прямая полоса хода высотой 4. Стандартный ProgressBar рисует линию тоньше и анимирует её сам.
/// </summary>
public sealed partial class FlatProgress : RangeBase
{
    private Rectangle? _bar;

    public FlatProgress()
    {
        DefaultStyleKey = typeof(FlatProgress);
        Maximum = 100d;
        SizeChanged += (_, _) => UpdateBar();
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _bar = GetTemplateChild("PART_Bar") as Rectangle;
        UpdateBar();
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        UpdateBar();
    }

    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
    {
        return new Microsoft.UI.Xaml.Automation.Peers.RangeBaseAutomationPeer(this);
    }

    private void UpdateBar()
    {
        if (_bar is not null && Maximum > 0d)
        {
            _bar.Width = ActualWidth * Math.Clamp(Value / Maximum, 0d, 1d);
        }
    }
}

using Microsoft.UI.Xaml;

namespace Clipora.App.Views;

/// <summary>
/// Преобразования для x:Bind.
/// </summary>
public static class BindingFunctions
{
    public static bool? IsSame(int current, int expected) => current == expected;

    public static bool? ToChecked(bool value) => value;

    public static Visibility ShowText(string? text)
    {
        return string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}

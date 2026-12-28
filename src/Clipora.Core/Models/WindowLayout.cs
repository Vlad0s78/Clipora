using System.Text.Json.Serialization;

namespace Clipora.Core.Models;

public sealed record WindowLayout(int WidthDip, int HeightDip, bool IsMaximized)
{
    public const int MinimumWidthDip = 1000;

    public const int MinimumHeightDip = 680;

    public const int MaximumSideDip = 20000;

    [JsonIgnore]
    public bool IsValid =>
        WidthDip >= MinimumWidthDip &&
        HeightDip >= MinimumHeightDip &&
        WidthDip <= MaximumSideDip &&
        HeightDip <= MaximumSideDip;

    /// <summary>
    /// Places a window so that it stays inside the work area of the screen. All values are physical pixels.
    /// </summary>
    public static (int X, int Y, int Width, int Height) FitToScreen(
        (int X, int Y, int Width, int Height) window,
        (int X, int Y, int Width, int Height) workArea)
    {
        // На ноутбуке с масштабом 150 % обычный размер выше экрана, и таймлайн внизу окна был бы не виден.
        int width = Math.Min(window.Width, workArea.Width);
        int height = Math.Min(window.Height, workArea.Height);
        return (
            Math.Clamp(window.X, workArea.X, workArea.X + workArea.Width - width),
            Math.Clamp(window.Y, workArea.Y, workArea.Y + workArea.Height - height),
            width,
            height);
    }
}

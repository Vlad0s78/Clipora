using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Clipora.App.Controls;

/// <summary>
/// Рисует сотни мелких прямоугольников в одну картинку. Линейка и волна из отдельных элементов
/// заметно тормозили бы при масштабировании.
/// </summary>
internal sealed class PixelSurface(Image target)
{
    private WriteableBitmap? _bitmap;
    private byte[] _pixels = [];
    private int _width;
    private int _height;
    private double _scale = 1d;

    public void Begin(double width, double height, double scale)
    {
        int pixelWidth = Math.Max(1, (int)Math.Round(width * scale));
        int pixelHeight = Math.Max(1, (int)Math.Round(height * scale));
        _scale = scale;
        if (_bitmap is null || pixelWidth != _width || pixelHeight != _height)
        {
            _width = pixelWidth;
            _height = pixelHeight;
            _bitmap = new WriteableBitmap(pixelWidth, pixelHeight);
            _pixels = new byte[pixelWidth * pixelHeight * 4];
            target.Source = _bitmap;
        }
        else
        {
            Array.Clear(_pixels);
        }

        target.Width = width;
        target.Height = height;
    }

    public void Fill(double x, double y, double width, double height, Color color)
    {
        // Тонкие риски не должны исчезать из-за округления.
        int left = (int)Math.Round(x * _scale);
        int top = (int)Math.Round(y * _scale);
        int right = Math.Max(left + 1, (int)Math.Round((x + width) * _scale));
        int bottom = Math.Max(top + 1, (int)Math.Round((y + height) * _scale));
        FillPixels(left, top, right, bottom, color);
    }

    public void FillDiamond(double centerX, double centerY, double radius, Color color)
    {
        int size = (int)Math.Round(radius * _scale);
        int middleX = (int)Math.Round(centerX * _scale);
        int middleY = (int)Math.Round(centerY * _scale);
        for (int offset = -size; offset <= size; offset++)
        {
            int half = size - Math.Abs(offset);
            FillPixels(middleX - half, middleY + offset, middleX + half + 1, middleY + offset + 1, color);
        }
    }

    public void End()
    {
        if (_bitmap is null)
        {
            return;
        }

        using Stream stream = _bitmap.PixelBuffer.AsStream();
        stream.Write(_pixels);
        _bitmap.Invalidate();
    }

    private void FillPixels(int left, int top, int right, int bottom, Color color)
    {
        left = Math.Clamp(left, 0, _width);
        right = Math.Clamp(right, 0, _width);
        top = Math.Clamp(top, 0, _height);
        bottom = Math.Clamp(bottom, 0, _height);
        for (int y = top; y < bottom; y++)
        {
            for (int index = (y * _width + left) * 4; index < (y * _width + right) * 4; index += 4)
            {
                _pixels[index] = color.B;
                _pixels[index + 1] = color.G;
                _pixels[index + 2] = color.R;
                _pixels[index + 3] = 255;
            }
        }
    }
}

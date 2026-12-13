using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using ZXing.Common;

namespace QrMost.App;

public sealed class QrCodeView : Control
{
    private BitMatrix? matrix;

    internal BitMatrix? Matrix
    {
        get => matrix;
        set
        {
            matrix = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double side = Math.Min(availableSize.Width, availableSize.Height);
        if (double.IsPositiveInfinity(side))
            side = 150;
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        if (Matrix is not { } code)
            return;

        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        double width = Bounds.Width * scale;
        double height = Bounds.Height * scale;
        double pixels = Math.Floor(Math.Min(width, height) / code.Width);
        if (pixels < 1)
            return;

        // Целое число экранных пикселей на квадрат QR. Белые поля входят в матрицу.
        double size = pixels / scale;
        double left = Math.Floor((width - code.Width * pixels) / 2) / scale;
        double top = Math.Floor((height - code.Height * pixels) / 2) / scale;
        for (int y = 0; y < code.Height; y++)
        {
            for (int x = 0; x < code.Width; x++)
            {
                if (code[x, y])
                    context.FillRectangle(Brushes.Black, new Rect(left + x * size, top + y * size, size, size));
            }
        }
    }
}

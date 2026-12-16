using Avalonia.Media;
using QrMost.Core;

namespace QrMost.App;

internal static class DrawingPalette
{
    // Порядок цветов соответствует DrawingColor, который передаётся второму устройству.
    private static readonly IBrush[] Colors =
    [
        Brush.Parse("#141414"), Brush.Parse("#D42E45"), Brush.Parse("#F48524"),
        Brush.Parse("#229E58"), Brush.Parse("#2762DB"), Brush.Parse("#8647C6")
    ];

    public static IBrush Color(DrawingColor color) => Colors[(int)color];

    public static double Width(DrawingWidth width) => width switch
    {
        DrawingWidth.Thin => 1.25,
        DrawingWidth.Thick => 5.5,
        _ => 2.5
    };
}

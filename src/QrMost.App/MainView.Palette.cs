using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private StrokeStyle brush;

    private void AddDrawingPalette()
    {
        (DrawingColor Color, string Name)[] colors =
        [
            (DrawingColor.Black, "Чёрный"), (DrawingColor.Red, "Красный"), (DrawingColor.Orange, "Оранжевый"),
            (DrawingColor.Green, "Зелёный"), (DrawingColor.Blue, "Синий"), (DrawingColor.Purple, "Фиолетовый")
        ];
        foreach (var color in colors)
        {
            var dot = new Ellipse { Width = 18, Height = 18, Fill = DrawingPalette.Color(color.Color) };
            var button = PaletteButton(color.Name, dot);
            button.Classes.Set("selected", color.Color == brush.Color);
            button.Click += (_, _) =>
            {
                brush = brush with { Color = color.Color };
                SelectBrush(DrawingColors, button);
            };
            DrawingColors.Children.Add(button);
        }

        (DrawingWidth Width, string Name)[] widths =
        [
            (DrawingWidth.Thin, "Тонкая линия"), (DrawingWidth.Medium, "Средняя линия"), (DrawingWidth.Thick, "Толстая линия")
        ];
        foreach (var width in widths)
        {
            var line = new Border
            {
                Width = 21, Height = DrawingPalette.Width(width.Width),
                CornerRadius = new CornerRadius(4), Background = DrawingPalette.Color(DrawingColor.Black)
            };
            var button = PaletteButton(width.Name, line);
            button.Classes.Set("selected", width.Width == brush.Width);
            button.Click += (_, _) =>
            {
                brush = brush with { Width = width.Width };
                SelectBrush(DrawingWidths, button);
            };
            DrawingWidths.Children.Add(button);
        }
    }

    private static Button PaletteButton(string name, Control sample)
    {
        var button = new Button { Content = sample };
        button.Classes.Add("inkChoice");
        AutomationProperties.SetName(button, name);
        ToolTip.SetTip(button, name);
        return button;
    }

    private void SelectBrush(StackPanel group, Button selected)
    {
        foreach (Control button in group.Children)
            button.Classes.Set("selected", button == selected);

        DrawingPad.SelectedBrush = brush;
        SetMoveMode(false);
    }

    private void ResizeDrawing(double width, double height)
    {
        double controls = width < 430 ? 242 : 198;
        if (DrawingInkTools.IsVisible)
            controls += width < 470 ? 84 : 46;
        DrawingPad.Width = DrawingPad.Height = Math.Clamp(Math.Min(width - 74, height - controls), 64, 410);
    }
}

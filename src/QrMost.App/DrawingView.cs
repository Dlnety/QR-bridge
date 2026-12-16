using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using QrMost.Core;

namespace QrMost.App;

public sealed class DrawingView : Control
{
    private const int LineLimit = 16_000;
    private static readonly int[] ZoomLevels = [100, 125, 150, 200, 250, 300, 400, 500, 600, 800];
    private static readonly Pen BorderPen = new(Brush.Parse("#DDD"), 1);
    private readonly Queue<DrawingLine> lines = new();
    private IPointer? pointer;
    private DrawingPoint last;
    private StrokeStyle strokeBrush;
    private Point lastScreen;
    private bool moving;
    private DrawingViewport viewport = DrawingViewport.Normal;
    private DrawingViewport? proposedViewport;

    public event Action<DrawingLine>? LineAdded;
    public event Action<DrawingViewport>? ViewportRequested;
    public bool CanZoom { get; set; }
    public bool MoveMode { get; private set; }
    public StrokeStyle SelectedBrush { get; set; }

    public void SetViewport(DrawingViewport view)
    {
        viewport = view;
        if (view == proposedViewport)
            proposedViewport = null;

        if (pointer is not null && !moving)
            last = ToDrawingPoint(lastScreen);
        InvalidateVisual();
    }

    public void DiscardViewportRequest() => proposedViewport = null;

    public void MoveCanvas(bool move)
    {
        if (MoveMode == move)
            return;
        ReleasePointer();
        MoveMode = move;
        Cursor = new Cursor(move ? StandardCursorType.SizeAll : StandardCursorType.Cross);
    }

    public void Zoom(int direction) => ZoomAt(direction, 0.5, 0.5);

    public void ResetZoom() => RequestViewport(DrawingViewport.Normal);

    public void AddLines(IReadOnlyList<DrawingLine> newLines)
    {
        foreach (DrawingLine line in newLines)
        {
            lines.Enqueue(line);
            if (lines.Count > LineLimit)
                lines.Dequeue();
        }
        InvalidateVisual();
    }

    public void Clear()
    {
        lines.Clear();
        InvalidateVisual();
    }

    public void ReleasePointer()
    {
        pointer?.Capture(null);
        pointer = null;
        moving = false;
    }

    public override void Render(DrawingContext context)
    {
        var area = new Rect(Bounds.Size).Deflate(0.5);
        if (area.Width <= 0 || area.Height <= 0)
            return;

        var frame = new RoundedRect(area, 14);
        context.DrawRectangle(Brushes.White, null, frame);
        // На каждом кадре строим геометрию штрихов в текущем масштабе.
        var pens = new Dictionary<StrokeStyle, Pen>();
        double scale = viewport.Scale * Math.Min(Bounds.Width, Bounds.Height) / 360;
        using (context.PushClip(frame))
        {
            foreach (DrawingLine line in lines)
            {
                Point from = OnScreen(line.From);
                Point to = OnScreen(line.To);
                if (!pens.TryGetValue(line.Brush, out Pen? ink))
                {
                    ink = new Pen(DrawingPalette.Color(line.Brush.Color),
                        DrawingPalette.Width(line.Brush.Width) * scale, lineCap: PenLineCap.Round);
                    pens.Add(line.Brush, ink);
                }

                double edge = ink.Thickness;
                if (Math.Max(from.X, to.X) < -edge || Math.Min(from.X, to.X) > Bounds.Width + edge
                    || Math.Max(from.Y, to.Y) < -edge || Math.Min(from.Y, to.Y) > Bounds.Height + edge)
                    continue;
                if (line.From == line.To)
                    context.DrawEllipse(ink.Brush, null, from, ink.Thickness / 2, ink.Thickness / 2);
                else
                    context.DrawLine(ink, from, to);
            }
        }
        context.DrawRectangle(null, BorderPen, frame);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs args)
    {
        var point = args.GetCurrentPoint(this);
        bool middle = args.Pointer.Type == PointerType.Mouse && point.Properties.IsMiddleButtonPressed;
        if (pointer is not null || (args.Pointer.Type == PointerType.Mouse && !middle && !point.Properties.IsLeftButtonPressed))
            return;
        if (middle && (!CanZoom || viewport.Percent == DrawingViewport.MinPercent))
            return;

        pointer = args.Pointer;
        pointer.Capture(this);
        moving = middle || MoveMode;
        lastScreen = point.Position;
        if (!moving)
        {
            last = ToDrawingPoint(lastScreen);
            strokeBrush = SelectedBrush;
            LineAdded?.Invoke(new DrawingLine(last, last, strokeBrush));
        }
        args.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs args)
    {
        if (args.Pointer != pointer)
            return;

        MovePointer(args.GetPosition(this));
        args.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs args)
    {
        if (args.Pointer != pointer)
            return;

        MovePointer(args.GetPosition(this));
        ReleasePointer();
        args.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs args)
    {
        if (args.Pointer == pointer)
        {
            pointer = null;
            moving = false;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs args)
    {
        if (!CanZoom || args.Delta.Y == 0)
            return;
        Point position = args.GetPosition(this);
        ZoomAt(Math.Sign(args.Delta.Y), position.X / Math.Max(1, Bounds.Width), position.Y / Math.Max(1, Bounds.Height));
        args.Handled = true;
    }

    private void ZoomAt(int direction, double x, double y)
    {
        DrawingViewport view = proposedViewport ?? viewport;
        int percent = direction > 0
            ? ZoomLevels.FirstOrDefault(level => level > view.Percent, DrawingViewport.MaxPercent)
            : ZoomLevels.LastOrDefault(level => level < view.Percent, DrawingViewport.MinPercent);
        RequestViewport(view.ZoomAt(percent, x, y));
    }

    private void RequestViewport(DrawingViewport view)
    {
        if (!CanZoom || view == (proposedViewport ?? viewport))
            return;
        proposedViewport = view;
        ViewportRequested?.Invoke(view);
    }

    private void MovePointer(Point position)
    {
        Vector delta = position - lastScreen;
        lastScreen = position;
        if (moving)
        {
            DrawingViewport view = proposedViewport ?? viewport;
            RequestViewport(view.MoveBy(delta.X / Math.Max(1, Bounds.Width), delta.Y / Math.Max(1, Bounds.Height)));
            return;
        }

        DrawingPoint next = ToDrawingPoint(position);
        if (next == last)
            return;
        LineAdded?.Invoke(new DrawingLine(last, next, strokeBrush));
        last = next;
    }

    private DrawingPoint ToDrawingPoint(Point point) =>
        new(ToAxis(point.X, Bounds.Width, viewport.X), ToAxis(point.Y, Bounds.Height, viewport.Y));

    private ushort ToAxis(double value, double size, double center) =>
        (ushort)Math.Round(Math.Clamp(center + (value / Math.Max(size, 1) - 0.5) / viewport.Scale, 0, 1)
            * ushort.MaxValue);

    private Point OnScreen(DrawingPoint point) =>
        new(ToScreenAxis(point.X, Bounds.Width, viewport.X), ToScreenAxis(point.Y, Bounds.Height, viewport.Y));

    private double ToScreenAxis(ushort value, double size, double center) =>
        (0.5 + (value / (double)ushort.MaxValue - center) * viewport.Scale) * size;
}

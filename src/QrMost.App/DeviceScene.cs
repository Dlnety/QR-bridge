using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using QrMost.Core;

namespace QrMost.App;

public sealed class DeviceScene : Control
{
    private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#111111"));
    private static readonly IBrush Screen = new SolidColorBrush(Color.Parse("#F7F7F7"));
    private static readonly IBrush Shadow = new SolidColorBrush(Color.Parse("#EEEEEE"));
    private static readonly Pen Outline = new(Ink, 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly Pen Detail = new(Ink, 2.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
    private static readonly Typeface LabelFont = new(new FontFamily("avares://QrMost.App/Assets/Fonts#Onest"),
        weight: FontWeight.SemiBold);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch time = Stopwatch.StartNew();
    private double pose, from, target, changedAt;
    private double outgoingAt = -1, incomingAt = -1;
    private double outgoingUntil, incomingUntil;
    private const double DeliveryTime = 0.95;
    private const double ArtHeight = 242;
    private const double HandY = 143;
    private string localName = "";
    private string peerName = "";
    private DeviceKind localKind;
    private DeviceKind peerKind;

    public DeviceScene()
    {
        timer.Tick += (_, _) => Advance();
        DetachedFromVisualTree += (_, _) => timer.Stop();
        AttachedToVisualTree += (_, _) => Advance();
    }

    internal void SetLocal(string name, DeviceKind kind)
    {
        localName = name;
        localKind = kind;
        InvalidateVisual();
    }

    internal void SetPeer(string name, DeviceKind kind)
    {
        peerName = name;
        peerKind = kind;
        MoveTo(1);
    }

    internal bool HandsJoined => target == 1 && pose == 1;
    internal double JoinedHandOffset => (HandY - ArtHeight / 2) * ArtScale(1);
    internal double LocalDeviceOffset => (LocalX - 320) * ArtScale(pose);
    internal double LocalDeviceTop
    {
        get
        {
            double scale = ArtScale(pose);
            return (Bounds.Height - ArtHeight * scale) / 2 + DeviceTop(localKind) * scale;
        }
    }
    internal event Action? LocalPositionChanged;

    private double LocalX => Mix(320, 170, pose);
    private static double DeviceTop(DeviceKind kind) => kind == DeviceKind.Phone ? 23 : 45;

    private double ArtScale(double progress) =>
        Math.Min(Bounds.Width / Mix(320, 570, progress), Bounds.Height / ArtHeight);

    internal void Release()
    {
        outgoingAt = incomingAt = -1;
        MoveTo(0);
    }

    internal void SetTransfers(bool outgoing, bool incoming)
    {
        double now = time.Elapsed.TotalSeconds;
        SetDirection(outgoing, now, ref outgoingAt, ref outgoingUntil);
        SetDirection(incoming, now, ref incomingAt, ref incomingUntil);
        Advance();
    }

    private static void SetDirection(bool active, double now, ref double start, ref double until)
    {
        if (active)
        {
            if (start < 0)
                start = now;
            until = double.PositiveInfinity;
        }
        else if (start >= 0 && double.IsPositiveInfinity(until))
        {
            // Даже короткая передача успевает завершить путь конверта.
            until = start + Math.Max(1, Math.Ceiling((now - start) / DeliveryTime)) * DeliveryTime;
        }
    }

    private void MoveTo(double value)
    {
        if (target == value)
            return;
        from = pose;
        target = value;
        changedAt = time.Elapsed.TotalSeconds;
        Advance();
    }

    private void Advance()
    {
        double now = time.Elapsed.TotalSeconds;
        double step = Math.Clamp((now - changedAt) / 0.48, 0, 1);
        double previous = pose;
        pose = Mix(from, target, step * step * (3 - 2 * step));
        if (pose != previous)
            LocalPositionChanged?.Invoke();
        if (outgoingAt >= 0 && now >= outgoingUntil)
            outgoingAt = -1;
        if (incomingAt >= 0 && now >= incomingUntil)
            incomingAt = -1;
        if (pose != target || outgoingAt >= 0 || incomingAt >= 0)
            timer.Start();
        else
            timer.Stop();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double scale = ArtScale(pose);
        if (scale <= 0)
            return;
        using var fit = context.PushTransform(Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation(Bounds.Width / 2 - 320 * scale, (Bounds.Height - ArtHeight * scale) / 2));

        double left = LocalX;
        double right = Mix(550, 470, pose);
        Point leftHand = DrawDevice(context, left, localName, localKind, 1);
        Point rightHand = default;
        if (pose > 0)
        {
            using var appear = context.PushOpacity(Math.Min(1, pose * 1.4));
            rightHand = DrawDevice(context, right, peerName, peerKind, -1);
        }
        if (target == 1 && pose > 0.93)
        {
            double now = time.Elapsed.TotalSeconds;
            if (outgoingAt >= 0)
                DrawEnvelope(context, Route(left, right, leftHand, rightHand, (now - outgoingAt) / DeliveryTime % 1), -5);
            if (incomingAt >= 0)
                DrawEnvelope(context, Route(left, right, leftHand, rightHand, 1 - (now - incomingAt) / DeliveryTime % 1),
                    outgoingAt >= 0 ? 13 : -5);
        }
    }

    private Point DrawDevice(DrawingContext context, double x, string name, DeviceKind kind, int facing)
    {
        bool phone = kind == DeviceKind.Phone;
        double half = phone ? 51 : 84;
        double top = DeviceTop(kind);
        double bottom = phone ? 192 : 177;
        context.DrawEllipse(Shadow, null, new Point(x, 226), phone ? 52 : 75, 6);

        foreach (int side in new[] { -1, 1 })
        {
            double legX = x + (phone ? 23 : 41) * side;
            Point foot = new(legX + side * 8, 217);
            Curve(context, Outline, new Point(legX, bottom - 4), new Point(legX, 207), foot);
            context.DrawLine(Outline, foot, new Point(foot.X + side * 12, 217));
        }

        Point loose = new(x - facing * (half + 27), 158);
        Curve(context, Outline, new Point(x - facing * (half - 2), 128),
            new Point(loose.X - facing * 10, 132), loose);
        context.DrawEllipse(Brushes.White, Detail, loose, 5, 5);

        Point hand = new(Mix(x + facing * (half + 27), 320, pose), Mix(158, HandY, pose));
        Curve(context, Outline, new Point(x + facing * (half - 2), 128),
            ArmBend(x, half, facing, hand), hand);
        context.DrawEllipse(Brushes.White, Detail, hand, 5, 5);

        context.DrawRectangle(Brushes.White, Outline, new Rect(x - half, top, half * 2, bottom - top),
            phone ? 24 : 15, phone ? 24 : 15);
        context.DrawRectangle(Screen, null, new Rect(x - half + 9, top + 9, half * 2 - 18, bottom - top - 18),
            phone ? 16 : 9, phone ? 16 : 9);
        if (phone)
        {
            context.DrawLine(Detail, new Point(x - 9, top + 14), new Point(x + 9, top + 14));
            context.DrawLine(Detail, new Point(x - 10, bottom - 11), new Point(x + 10, bottom - 11));
        }
        else
        {
            context.DrawRectangle(Brushes.White, Outline, new Rect(x - half - 13, bottom - 10, (half + 13) * 2, 15), 7, 7);
            context.DrawLine(Detail, new Point(x - 14, bottom - 3), new Point(x + 14, bottom - 3));
        }

        context.DrawEllipse(Ink, null, new Point(x - 17, 91), 3.2, 5);
        context.DrawEllipse(Ink, null, new Point(x + 17, 91), 3.2, 5);
        Curve(context, Detail, new Point(x - 7, 100), new Point(x, 113), new Point(x + 7, 100));

        var label = new FormattedText(name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            LabelFont, phone ? 13 : 15, Ink)
        {
            MaxTextWidth = half * 2 - 24,
            MaxLineCount = phone ? 3 : 2,
            Trimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center
        };
        context.DrawText(label, new Point(x - label.MaxTextWidth / 2, 122));
        return hand;
    }

    private Point Route(double left, double right, Point leftHand, Point rightHand, double progress)
    {
        double leftHalf = localKind == DeviceKind.Phone ? 51 : 84;
        double rightHalf = peerKind == DeviceKind.Phone ? 51 : 84;
        if (progress < 0.5)
            return Bezier(new Point(left + leftHalf, 127), ArmBend(left, leftHalf, 1, leftHand), leftHand, progress * 2);
        return Bezier(rightHand, ArmBend(right, rightHalf, -1, rightHand), new Point(right - rightHalf, 127),
            (progress - 0.5) * 2);
    }

    private static void DrawEnvelope(DrawingContext context, Point point, double lift)
    {
        double x = point.X;
        double y = point.Y + lift;
        context.DrawRectangle(Brushes.White, Detail, new Rect(x - 13, y - 9, 26, 18), 4, 4);
        context.DrawLine(Detail, new Point(x - 9, y - 5), new Point(x, y + 1));
        context.DrawLine(Detail, new Point(x, y + 1), new Point(x + 9, y - 5));
    }

    private static Point ArmBend(double x, double half, int facing, Point hand) =>
        new(Mix(x + facing * half, hand.X, 0.55), 108);
    private static Point Bezier(Point a, Point b, Point c, double t) =>
        new(Mix(Mix(a.X, b.X, t), Mix(b.X, c.X, t), t), Mix(Mix(a.Y, b.Y, t), Mix(b.Y, c.Y, t), t));
    private static double Mix(double a, double b, double step) => a + (b - a) * step;

    private static void Curve(DrawingContext context, Pen pen, Point from, Point bend, Point to)
    {
        var line = new StreamGeometry();
        using (var path = line.Open())
        {
            path.BeginFigure(from, false);
            path.QuadraticBezierTo(bend, to);
            path.EndFigure(false);
        }
        context.DrawGeometry(null, pen, line);
    }
}

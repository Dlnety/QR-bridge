namespace QrMost.Core;

// Область просмотра задаётся в координатах полотна от 0 до 1.
public sealed record DrawingViewport
{
    public const int MinPercent = 100;
    public const int MaxPercent = 800;
    public static DrawingViewport Normal { get; } = new(MinPercent, 0.5, 0.5);

    public int Percent { get; }
    public double X { get; }
    public double Y { get; }
    public double Scale => Percent / 100.0;

    private DrawingViewport(int percent, double x, double y)
    {
        Percent = Math.Clamp(percent, MinPercent, MaxPercent);
        double half = 0.5 / Scale;
        X = Math.Clamp(x, half, 1 - half);
        Y = Math.Clamp(y, half, 1 - half);
    }

    public DrawingViewport ZoomAt(int percent, double x = 0.5, double y = 0.5)
    {
        double nextScale = Math.Clamp(percent, MinPercent, MaxPercent) / 100.0;
        double shift = 1 / Scale - 1 / nextScale;
        return new DrawingViewport(percent, X + (x - 0.5) * shift, Y + (y - 0.5) * shift);
    }

    public DrawingViewport MoveBy(double x, double y) => new(Percent, X - x / Scale, Y - y / Scale);

    internal static DrawingViewport FromPacket(int percent, double x, double y)
    {
        if (percent is < MinPercent or > MaxPercent || !double.IsFinite(x) || !double.IsFinite(y)
            || x is < 0 or > 1 || y is < 0 or > 1)
            throw new InvalidDataException("Некорректная область просмотра полотна.");
        return new DrawingViewport(percent, x, y);
    }
}

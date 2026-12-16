using System.Buffers.Binary;

namespace QrMost.Core;

// Точки задаются от 0 до 65535 по каждой оси, независимо от размера экрана.
public readonly record struct DrawingPoint(ushort X, ushort Y);

public enum DrawingColor : byte { Black, Red, Orange, Green, Blue, Purple }

public enum DrawingWidth : byte { Medium, Thin, Thick }

public readonly record struct StrokeStyle(DrawingColor Color, DrawingWidth Width);

public readonly record struct DrawingLine(DrawingPoint From, DrawingPoint To, StrokeStyle Brush = default);

public sealed class DrawingEventArgs(IReadOnlyList<DrawingLine> lines, bool cleared, DrawingViewport? viewport = null) : EventArgs
{
    public IReadOnlyList<DrawingLine> Lines { get; } = lines;
    public bool Cleared { get; } = cleared;
    public DrawingViewport? Viewport { get; } = viewport;
}

internal static class DrawingPacket
{
    private const int LineSize = 8;
    private const int InkLineSize = 10;
    private const int ViewportSize = 19;
    private const byte ViewportMarker = 1;
    public const int MaxSize = BridgeConnection.MaxDrawingLines * LineSize;
    public const int MaxInkSize = BridgeConnection.MaxDrawingLines * InkLineSize;
    public static byte[] Clear() => [0];

    public static byte[] Write(DrawingViewport viewport)
    {
        var data = new byte[ViewportSize];
        data[0] = ViewportMarker;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1), (ushort)viewport.Percent);
        BinaryPrimitives.WriteDoubleBigEndian(data.AsSpan(3), viewport.X);
        BinaryPrimitives.WriteDoubleBigEndian(data.AsSpan(11), viewport.Y);
        return data;
    }

    public static byte[] Write(IReadOnlyList<DrawingLine> lines, bool colored)
    {
        if (lines.Count is < 1 or > BridgeConnection.MaxDrawingLines)
            throw new ArgumentOutOfRangeException(nameof(lines));

        int size = colored ? InkLineSize : LineSize;
        var data = new byte[lines.Count * size];
        for (int index = 0; index < lines.Count; index++)
        {
            var part = data.AsSpan(index * size, size);
            DrawingLine line = lines[index];
            WritePoint(part, line.From);
            WritePoint(part[4..], line.To);
            if (colored)
            {
                if (!Enum.IsDefined(line.Brush.Color) || !Enum.IsDefined(line.Brush.Width))
                    throw new ArgumentException("Выберите цвет и толщину кисти из палитры.", nameof(lines));
                part[8] = (byte)line.Brush.Color;
                part[9] = (byte)line.Brush.Width;
            }
        }
        return data;
    }

    public static DrawingEventArgs Read(byte[] data, bool colored)
    {
        if (!colored && data.Length == 1 && data[0] == 0)
            return new DrawingEventArgs([], cleared: true);
        if (!colored && data.Length == ViewportSize && data[0] == ViewportMarker)
        {
            var viewport = DrawingViewport.FromPacket(BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(1)),
                BinaryPrimitives.ReadDoubleBigEndian(data.AsSpan(3)), BinaryPrimitives.ReadDoubleBigEndian(data.AsSpan(11)));
            return new DrawingEventArgs([], cleared: false, viewport);
        }
        int size = colored ? InkLineSize : LineSize;
        int limit = colored ? MaxInkSize : MaxSize;
        if (data.Length == 0 || data.Length > limit || data.Length % size != 0)
            throw new InvalidDataException("Не удалось прочитать штрихи.");

        var lines = new DrawingLine[data.Length / size];
        for (int index = 0; index < lines.Length; index++)
        {
            var part = data.AsSpan(index * size, size);
            StrokeStyle brush = colored ? new((DrawingColor)part[8], (DrawingWidth)part[9]) : default;
            if (!Enum.IsDefined(brush.Color) || !Enum.IsDefined(brush.Width))
                throw new InvalidDataException("Не удалось прочитать цвет или толщину штриха.");
            lines[index] = new DrawingLine(ReadPoint(part), ReadPoint(part[4..]), brush);
        }
        return new DrawingEventArgs(Array.AsReadOnly(lines), cleared: false);
    }

    private static void WritePoint(Span<byte> data, DrawingPoint point)
    {
        BinaryPrimitives.WriteUInt16BigEndian(data, point.X);
        BinaryPrimitives.WriteUInt16BigEndian(data[2..], point.Y);
    }

    private static DrawingPoint ReadPoint(ReadOnlySpan<byte> data) =>
        new(BinaryPrimitives.ReadUInt16BigEndian(data), BinaryPrimitives.ReadUInt16BigEndian(data[2..]));
}

namespace QrMost.Core;

public sealed partial class BridgeConnection
{
    public const int MaxDrawingLines = 64;
    private readonly bool isHost;

    public event EventHandler<DrawingEventArgs>? DrawingChanged;

    public Task SendDrawingAsync(IReadOnlyList<DrawingLine> lines) =>
        SendDrawingAsync(DrawingPacket.Write(lines, SupportsDrawingPalette), SupportsDrawingPalette ? FrameType.DrawingInk : FrameType.Drawing);

    public Task ClearDrawingAsync() => SendDrawingAsync(DrawingPacket.Clear());

    public Task SetDrawingViewportAsync(DrawingViewport viewport)
    {
        ArgumentNullException.ThrowIfNull(viewport);
        if (!SupportsDrawingZoom)
            throw new InvalidOperationException("Обновите QR-мост на втором устройстве, чтобы менять масштаб вместе.");
        return SendDrawingAsync(DrawingPacket.Write(viewport));
    }

    private async Task SendDrawingAsync(byte[] data, FrameType type = FrameType.Drawing)
    {
        if (!SupportsDrawing)
            throw new InvalidOperationException("На втором устройстве рисование недоступно.");
        await gate.WaitAsync(stop.Token);
        try
        {
            if (isHost)
                await ShareDrawingAsync(type, data, DrawingPacket.Read(data, type == FrameType.DrawingInk));
            else
                await WriteAsync(type, data);
        }
        finally { gate.Release(); }
    }

    private async Task ReceiveDrawingAsync(FrameType type, byte[] data)
    {
        if (!SupportsDrawing)
            throw new InvalidDataException("Совместное рисование не поддерживается.");

        bool colored = type == FrameType.DrawingInk;
        if (colored && !SupportsDrawingPalette)
            throw new InvalidDataException("Палитра недоступна для этого подключения.");

        DrawingEventArgs drawing = DrawingPacket.Read(data, colored);
        if (drawing.Viewport is not null && !SupportsDrawingZoom)
            throw new InvalidDataException("Общий масштаб полотна недоступен.");
        if (isHost)
            await ShareDrawingAsync(type, data, drawing);
        else
            DrawingChanged?.Invoke(this, drawing);
    }

    // Устройство, показавшее QR, задаёт порядок изменений полотна для обоих экранов.
    private async Task ShareDrawingAsync(FrameType type, byte[] data, DrawingEventArgs drawing)
    {
        await WriteAsync(type, data);
        DrawingChanged?.Invoke(this, drawing);
    }
}

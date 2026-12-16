using Avalonia.Interactivity;
using Avalonia.Threading;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private readonly DispatcherTimer drawingTimer = new() { Interval = TimeSpan.FromMilliseconds(25) };
    private readonly Queue<DrawingLine> drawingLines = new();
    private DrawingViewport? pendingViewport;
    private bool sendingDrawing;
    private bool clearDrawing;
    private bool drawingOpened;

    private void DrawingClick(object? sender, RoutedEventArgs args)
    {
        if (connection is not { SupportsDrawing: true })
        {
            Say("Для рисования откройте обновлённое приложение на обоих устройствах.");
            return;
        }
        drawingOpened = true;
        DrawingZoomTools.IsVisible = DrawingPad.CanZoom = connection.SupportsDrawingZoom;
        DrawingInkTools.IsVisible = connection.SupportsDrawingPalette;
        DrawingPad.SelectedBrush = connection.SupportsDrawingPalette ? brush : default;
        ResizeDrawing(Bounds.Width, Bounds.Height);
        ShowOverlay(DrawingPanel, "Совместное рисование");
    }

    private void ZoomInClick(object? sender, RoutedEventArgs args) => DrawingPad.Zoom(1);

    private void ZoomOutClick(object? sender, RoutedEventArgs args) => DrawingPad.Zoom(-1);

    private void ZoomResetClick(object? sender, RoutedEventArgs args) => DrawingPad.ResetZoom();

    private void MoveDrawingClick(object? sender, RoutedEventArgs args) => SetMoveMode(!DrawingPad.MoveMode);

    private void SetMoveMode(bool move)
    {
        DrawingPad.MoveCanvas(move);
        MoveDrawingButton.Classes.Set("primary", move);
        MoveDrawingButton.Classes.Set("outline", !move);
    }

    private void ApplyViewport(DrawingViewport view)
    {
        DrawingPad.SetViewport(view);
        bool zoomed = view.Percent > DrawingViewport.MinPercent;
        ZoomResetButton.Content = $"{view.Percent}%";
        ZoomOutButton.IsEnabled = ZoomResetButton.IsEnabled = MoveDrawingButton.IsEnabled = zoomed;
        ZoomInButton.IsEnabled = view.Percent < DrawingViewport.MaxPercent;
        if (!zoomed)
            SetMoveMode(false);
    }

    private void QueueViewport(DrawingViewport view)
    {
        pendingViewport = view;
        drawingTimer.Start();
    }

    private void QueueLine(DrawingLine line)
    {
        if (drawingLines.Count == BridgeConnection.MaxDrawingLines * 4)
            drawingLines.Dequeue();
        drawingLines.Enqueue(line);
        drawingTimer.Start();
    }

    private void ClearDrawingClick(object? sender, RoutedEventArgs args)
    {
        DrawingPad.ReleasePointer();
        drawingLines.Clear();
        clearDrawing = true;
        drawingTimer.Start();
    }

    private async void SendDrawing(object? sender, EventArgs args)
    {
        if (sendingDrawing || connection is not { } current)
            return;
        if (!clearDrawing && pendingViewport is null && drawingLines.Count == 0)
        {
            drawingTimer.Stop();
            return;
        }

        sendingDrawing = true;
        try
        {
            if (clearDrawing)
            {
                clearDrawing = false;
                await current.ClearDrawingAsync();
            }
            else if (pendingViewport is { } view)
            {
                pendingViewport = null;
                await current.SetDrawingViewportAsync(view);
            }
            else
            {
                var lines = new DrawingLine[Math.Min(drawingLines.Count, BridgeConnection.MaxDrawingLines)];
                for (int index = 0; index < lines.Length; index++)
                    lines[index] = drawingLines.Dequeue();
                await current.SendDrawingAsync(lines);
            }
        }
        catch (Exception error)
        {
            if (connection == current)
            {
                drawingTimer.Stop();
                clearDrawing = false;
                pendingViewport = null;
                DrawingPad.DiscardViewportRequest();
                drawingLines.Clear();
                Say(Describe(error));
            }
        }
        finally { sendingDrawing = false; }
    }

    private void DrawingChanged(object? sender, DrawingEventArgs change) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(sender, connection))
                return;
            if (change.Cleared)
            {
                DrawingPad.Clear();
                return;
            }

            if (change.Viewport is { } view)
                ApplyViewport(view);
            else
                DrawingPad.AddLines(change.Lines);
            if (!drawingOpened && !Overlay.IsVisible && !OfferPanel.IsVisible && !LinkPanel.IsVisible && !preparingFile)
                DrawingClick(null, new RoutedEventArgs());
        });

    private void ResetDrawing()
    {
        drawingTimer.Stop();
        drawingLines.Clear();
        pendingViewport = null;
        clearDrawing = drawingOpened = false;
        DrawingPad.CanZoom = false;
        DrawingPad.DiscardViewportRequest();
        DrawingPad.ReleasePointer();
        DrawingPad.Clear();
        ApplyViewport(DrawingViewport.Normal);
        if (Overlay.IsVisible && DrawingPanel.IsVisible)
            HideOverlay();
    }
}

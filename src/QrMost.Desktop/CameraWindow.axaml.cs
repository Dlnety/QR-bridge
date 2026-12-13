using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using QrMost.App;
using QrMost.Core;

namespace QrMost.Desktop;

public sealed partial class CameraWindow : Window
{
    private const string ScanHint = "Наведите выбранную камеру на QR-код QR-моста.";
    private readonly CancellationTokenSource stopped = new();
    private readonly SemaphoreSlim cameraLock = new(1, 1);
    private CancellationTokenSource? cameraStop;
    private Task scanning = Task.CompletedTask;
    private Task listing = Task.CompletedTask;
    private bool closed;

    public CameraWindow()
    {
        InitializeComponent();
        Opened += (_, _) => listing = FindCamerasAsync();
    }

    public static async Task<string?> ScanAsync(Window owner)
    {
        var scanner = new CameraWindow();
        string? text = await scanner.ShowDialog<string?>(owner);
        await Task.WhenAll(scanner.listing, scanner.scanning);
        scanner.stopped.Dispose();
        scanner.cameraLock.Dispose();
        return text;
    }

    private async Task FindCamerasAsync()
    {
        try
        {
            var cameras = await DesktopCamera.FindAsync(stopped.Token);
            if (closed)
                return;
            Cameras.ItemsSource = cameras;
            if (cameras.Length == 0)
                Hint.Text = "Камеры не найдены. Проверьте подключение и доступ к камере в настройках системы.";
            else
                Cameras.SelectedIndex = 0;
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error);
            if (!closed)
                Hint.Text = "Не удалось получить список камер. Проверьте доступ к камере в настройках системы.";
        }
    }

    private void CameraChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (closed || Cameras.SelectedItem is not DesktopCamera camera)
            return;

        cameraStop?.Cancel();
        var next = CancellationTokenSource.CreateLinkedTokenSource(stopped.Token);
        cameraStop = next;
        ClearPreview();
        Hint.Text = "Подключаем камеру…";
        scanning = ScanCameraAsync(camera, next);
    }

    private async Task ScanCameraAsync(DesktopCamera camera, CancellationTokenSource stop)
    {
        await cameraLock.WaitAsync();
        try
        {
            if (stop.IsCancellationRequested)
                return;

            long nextScan = 0;
            int previewPending = 0;
            bool foreignCode = false;
            await Task.Run(() => camera.RunAsync(frame =>
            {
                if (stop.IsCancellationRequested || Interlocked.Exchange(ref previewPending, 1) != 0)
                    return;

                string? code = null;
                long now = Environment.TickCount64;
                if (now >= nextScan)
                {
                    nextScan = now + 250;
                    try
                    {
                        using var stream = new MemoryStream(frame, writable: false);
                        code = QrImageCode.Read(stream);
                    }
                    catch (InvalidDataException) { }
                }

                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (stop.IsCancellationRequested || closed)
                            return;
                        if (Invitation.TryRead(code, out var invite))
                        {
                            Close(invite.Text);
                            return;
                        }

                        if (code is not null)
                            foreignCode = true;
                        using var stream = new MemoryStream(frame, writable: false);
                        var bitmap = new Bitmap(stream);
                        var old = Preview.Source as Bitmap;
                        Preview.Source = bitmap;
                        old?.Dispose();
                        Guide.IsVisible = true;
                        Hint.Text = foreignCode ? "Это не QR-код QR-моста. Наведите камеру на приглашение." : ScanHint;
                    }
                    catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
                    finally { Interlocked.Exchange(ref previewPending, 0); }
                });
            }, stop.Token));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error);
            if (!stop.IsCancellationRequested && !closed)
                Hint.Text = "Камера недоступна. Закройте приложения, которые её используют, или выберите другую камеру.";
        }
        finally
        {
            if (cameraStop == stop)
                cameraStop = null;
            stop.Dispose();
            cameraLock.Release();
        }
    }

    private void ClearPreview()
    {
        var old = Preview.Source as Bitmap;
        Preview.Source = null;
        old?.Dispose();
        Guide.IsVisible = false;
    }

    private void CloseClick(object? sender, RoutedEventArgs args) => Close();

    protected override void OnKeyDown(KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            Close();
        }
        base.OnKeyDown(args);
    }

    protected override void OnClosed(EventArgs args)
    {
        closed = true;
        stopped.Cancel();
        ClearPreview();
        base.OnClosed(args);
    }
}

using FlashCap;

namespace QrMost.Desktop;

internal sealed class DesktopCamera
{
    private sealed record Source(CaptureDeviceDescriptor Device, VideoCharacteristics[] Modes);

    private readonly string name;
    private readonly Source[] sources;

    private DesktopCamera(string name, Source[] sources)
    {
        this.name = name;
        this.sources = sources;
    }

    public override string ToString() => name;

    public static async Task<DesktopCamera[]> FindAsync(CancellationToken stop)
    {
        var devices = await Task.Run(() => new CaptureDevices().GetDescriptorsAsync(stop), stop);
        var available = devices.Select(device => new Source(device, FindModes(device)))
            .Where(source => source.Modes.Length > 0).ToArray();
        if (OperatingSystem.IsWindows() && available.Any(source => !IsDefaultCamera(source)))
            available = available.Where(source => !IsDefaultCamera(source)).ToArray();

        var cameras = new List<DesktopCamera>();
        foreach (var group in available.GroupBy(source => source.Device.Name ?? "Камера"))
        {
            // Одна камера может быть видна через несколько драйверов.
            // Камеры с одинаковым именем внутри одного драйвера остаются отдельными.
            var drivers = group.GroupBy(source => source.Device.DeviceType).Select(driver => driver.ToArray()).ToArray();
            int count = drivers.Max(driver => driver.Length);
            for (int index = 0; index < count; index++)
            {
                string label = count == 1 ? group.Key : $"{group.Key} ({index + 1})";
                var choices = drivers.Where(driver => driver.Length > index).Select(driver => driver[index]).ToArray();
                cameras.Add(new DesktopCamera(label, choices));
            }
        }
        return cameras.ToArray();
    }

    private static bool IsDefaultCamera(Source source) =>
        string.Equals(source.Device.Name, "Default", StringComparison.OrdinalIgnoreCase);

    private static VideoCharacteristics[] FindModes(CaptureDeviceDescriptor device) =>
        device.Characteristics
            .Where(mode => mode.Width > 0 && mode.Height > 0 && mode.PixelFormat != PixelFormats.Unknown)
            .OrderBy(mode => Math.Abs(mode.Width - 1280) + Math.Abs(mode.Height - 720))
            .ThenByDescending(mode => mode.PixelFormat == PixelFormats.JPEG)
            .DistinctBy(mode => (mode.Width, mode.Height, mode.PixelFormat))
            .Take(3).ToArray();

    public async Task RunAsync(Action<byte[]> show, CancellationToken stop)
    {
        Exception? lastError = null;
        foreach (var source in sources)
        {
            foreach (var mode in source.Modes)
            {
                stop.ThrowIfCancellationRequested();
                try { await RunModeAsync(source.Device, mode, show, stop); }
                catch (Exception error) when (!stop.IsCancellationRequested) { lastError = error; }
            }
        }
        stop.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Не удалось запустить камеру.", lastError);
    }

    private static async Task RunModeAsync(CaptureDeviceDescriptor device, VideoCharacteristics mode,
        Action<byte[]> show, CancellationToken stop)
    {
        long nextFrame = 0;
        var firstFrame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var camera = await device.OpenAsync(mode, frame =>
        {
            try
            {
                long now = Environment.TickCount64;
                if (stop.IsCancellationRequested || now < nextFrame)
                    return;
                nextFrame = now + 100;
                show(frame.Buffer.CopyImage());
                firstFrame.TrySetResult();
            }
            catch (Exception error) { firstFrame.TrySetException(error); }
        }, stop);
        await camera.StartAsync(stop);
        try
        {
            await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(8), stop);
            await Task.Delay(Timeout.Infinite, stop);
        }
        finally
        {
            await camera.StopAsync();
        }
    }
}

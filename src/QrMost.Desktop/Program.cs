using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace QrMost.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        App.App.ScanCamera = ScanAsync;
        AppBuilder.Configure<App.App>().UsePlatformDetect().LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }

    private static Task<string?> ScanAsync() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }
            ? CameraWindow.ScanAsync(window)
            : Task.FromResult<string?>(null);
}


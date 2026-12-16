using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

namespace QrMost.App;

public sealed partial class App : Application
{
    // Мобильная точка входа подставляет свою камеру.
    public static Func<Task<string?>>? ScanCamera { get; set; }
    public static Func<Task<(string Name, Stream Data)?>>? PickPhoto { get; set; }
    public static Func<byte[], Task<bool>>? SaveQrImage { get; set; }
    public static Func<string, bool>? OpenReceivedFile { get; set; }
    public static Func<IReadOnlyList<System.Net.IPAddress>> FindAddresses { get; set; } = Core.Invitation.FindAddresses;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var view = new MainView();
            using var icon = AssetLoader.Open(new Uri("avares://QrMost.App/Assets/icon.ico"));
            var window = new Window
            {
                Title = "QR-мост",
                Width = 1080,
                Height = 750,
                MinWidth = 350,
                MinHeight = 440,
                Icon = new WindowIcon(icon),
                WindowState = WindowState.Maximized,
                Content = view
            };
            window.AddHandler(InputElement.KeyDownEvent, view.KeyPressed, RoutingStrategies.Tunnel);
            desktop.MainWindow = window;
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = () => new MainView();
        else if (ApplicationLifetime is ISingleViewApplicationLifetime mobile)
            mobile.MainView = new MainView();

        base.OnFrameworkInitializationCompleted();
    }
}

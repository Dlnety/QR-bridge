using Avalonia.iOS;
using Foundation;
using UIKit;

namespace QrMost.Mobile.IosHost;

internal static class Program
{
    private static void Main(string[] args)
    {
        QrMost.App.App.ScanCamera = CameraView.ScanAsync;
        QrMost.App.App.PickPhoto = PhotoPicker.PickAsync;
        QrMost.App.App.OpenReceivedFile = ReceivedFilePreview.Open;
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<QrMost.App.App>
{
    internal static UIViewController TopController()
    {
        var controller = UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
            .SelectMany(scene => scene.Windows).FirstOrDefault(window => window.IsKeyWindow)?.RootViewController
            ?? throw new InvalidOperationException("Окно приложения недоступно.");
        while (controller.PresentedViewController is { } presented)
            controller = presented;
        return controller;
    }
}


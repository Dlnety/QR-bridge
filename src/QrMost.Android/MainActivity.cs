using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

namespace QrMost.Mobile.AndroidHost;

[Activity(Label = "QR-мост", Theme = "@style/QrMostTheme", MainLauncher = true,
    Exported = true, ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int CameraRequest = 700;
    private const int SaveQrRequest = 701;
    private TaskCompletionSource<string?>? result;
    private TaskCompletionSource<global::Android.Net.Uri?>? qrDestination;

    protected override void OnCreate(Bundle? state)
    {
        if (PackageManager?.HasSystemFeature(global::Android.Content.PM.PackageManager.FeatureCameraAny) == true)
            QrMost.App.App.ScanCamera = ScanAsync;
        QrMost.App.App.FindAddresses = LocalAddresses.Find;
        QrMost.App.App.SaveQrImage = SaveQrAsync;
        QrMost.App.App.OpenReceivedFile = OpenReceived;
        base.OnCreate(state);
    }

    private bool OpenReceived(string path)
    {
        using var file = new Java.IO.File(path);
        using var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, ReceivedFileProvider.Authority, file);
        string extension = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        string mime = global::Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension) ?? "application/octet-stream";
        using var intent = new Intent(Intent.ActionView);
        intent.SetDataAndType(uri, mime);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission);
        try
        {
            StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException) { return false; }
    }

    private Task<string?> ScanAsync()
    {
        if (result is not null)
            return result.Task;

        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        result = completion;
        try
        {
            StartActivityForResult(new Intent(this, typeof(CameraActivity)), CameraRequest);
        }
        catch (Exception error)
        {
            result = null;
            completion.TrySetException(error);
        }
        return completion.Task;
    }

    private async Task<bool> SaveQrAsync(byte[] png)
    {
        if (qrDestination is not null)
            return false;

        var completion = new TaskCompletionSource<global::Android.Net.Uri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        qrDestination = completion;
        try
        {
            // Android создаёт отдельный документ и подбирает номер при совпадении имени.
            using var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("image/png");
            intent.PutExtra(Intent.ExtraTitle, "qr-most.png");
            StartActivityForResult(intent, SaveQrRequest);

            using var destination = await completion.Task;
            if (destination is null)
                return false;

            await using var output = ContentResolver?.OpenOutputStream(destination)
                ?? throw new IOException("Не удалось открыть выбранное место для сохранения QR-кода.");
            await output.WriteAsync(png);
            return true;
        }
        finally
        {
            qrDestination = null;
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == SaveQrRequest)
        {
            qrDestination?.TrySetResult(resultCode == Result.Ok ? data?.Data : null);
            return;
        }

        if (requestCode != CameraRequest)
            return;

        var completion = result;
        result = null;
        if (data?.GetStringExtra("error") is { } message)
            completion?.TrySetException(new InvalidOperationException(message));
        else
            completion?.TrySetResult(resultCode == Result.Ok ? data?.GetStringExtra("invite") : null);
    }

    protected override void OnDestroy()
    {
        result?.TrySetResult(null);
        qrDestination?.TrySetResult(null);
        if (QrMost.App.App.SaveQrImage == SaveQrAsync)
            QrMost.App.App.SaveQrImage = null;
        if (QrMost.App.App.ScanCamera == ScanAsync)
            QrMost.App.App.ScanCamera = null;
        if (QrMost.App.App.OpenReceivedFile == OpenReceived)
            QrMost.App.App.OpenReceivedFile = null;
        base.OnDestroy();
    }
}


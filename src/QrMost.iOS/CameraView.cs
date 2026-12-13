using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using QrMost.Core;
using UIKit;

namespace QrMost.Mobile.IosHost;

internal sealed class CameraView : UIViewController
{
    private readonly TaskCompletionSource<string?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly DispatchQueue queue = new("org.qrmost.camera");
    private readonly AVCaptureSession session = new();
    private readonly AVCaptureMetadataOutput output = new();
    private AVCaptureDeviceInput input;
    private readonly AVCaptureVideoPreviewLayer preview;
    private readonly Reader reader;
    private readonly UILabel hint;
    private readonly UIButton close;
    private readonly UIButton? swap;
    private bool finished;

    private CameraView(AVCaptureDevice device, bool canSwitch)
    {
        input = AVCaptureDeviceInput.FromDevice(device, out var error)
            ?? throw new InvalidOperationException(error?.LocalizedDescription ?? "Не удалось открыть камеру.");
        if (!session.CanAddInput(input) || !session.CanAddOutput(output))
            throw new InvalidOperationException("Камера недоступна.");

        reader = new Reader(this);
        session.AddInput(input);
        session.AddOutput(output);
        output.SetDelegate(reader, DispatchQueue.MainQueue);
        output.MetadataObjectTypes = AVMetadataObjectType.QRCode;
        preview = new AVCaptureVideoPreviewLayer(session) { VideoGravity = AVLayerVideoGravity.ResizeAspectFill };

        hint = new UILabel
        {
            Text = "Наведите камеру на QR-код QR-моста",
            TextAlignment = UITextAlignment.Center,
            Lines = 0,
            TextColor = UIColor.White,
            BackgroundColor = UIColor.FromRGBA(17, 17, 17, 222),
            Font = UIFont.SystemFontOfSize(17)
        };
        close = UIButton.FromType(UIButtonType.System);
        close.SetTitle("Закрыть", UIControlState.Normal);
        close.SetTitleColor(UIColor.Black, UIControlState.Normal);
        close.BackgroundColor = UIColor.White;
        close.Layer.CornerRadius = 18;
        close.TouchUpInside += (_, _) => Finish(null);

        if (canSwitch)
        {
            swap = UIButton.FromType(UIButtonType.System);
            swap.SetTitle("Сменить камеру", UIControlState.Normal);
            swap.SetTitleColor(UIColor.Black, UIControlState.Normal);
            swap.BackgroundColor = UIColor.White;
            swap.Layer.CornerRadius = 18;
            swap.TouchUpInside += (_, _) => SwitchCamera();
        }
        ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
    }

    public static async Task<string?> ScanAsync()
    {
        using var back = FindCamera(AVCaptureDevicePosition.Back);
        using var front = FindCamera(AVCaptureDevicePosition.Front);
        using var fallback = back is null && front is null ? AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video) : null;
        var device = back ?? front ?? fallback;
        if (device is null)
            throw new InvalidOperationException("Камера недоступна. Можно выбрать изображение QR.");

        if (!await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video))
            throw new UnauthorizedAccessException("Разрешите QR-мосту доступ к камере в настройках iOS.");

        var parent = AppDelegate.TopController();
        if (parent is CameraView open)
            return await open.result.Task;

        using var camera = new CameraView(device, back is not null && front is not null);
        parent.PresentViewController(camera, true, null);
        return await camera.result.Task;
    }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        View!.BackgroundColor = UIColor.Black;
        View.Layer.AddSublayer(preview);
        View.AddSubview(hint);
        View.AddSubview(close);
        if (swap is not null)
            View.AddSubview(swap);
        queue.DispatchAsync(session.StartRunning);
    }

    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        var view = View!;
        preview.Frame = view.Bounds;
        var bottom = view.SafeAreaInsets.Bottom;
        hint.Frame = new CGRect(0, view.Bounds.Height - 84 - bottom, view.Bounds.Width, 84 + bottom);
        close.Frame = new CGRect(view.Bounds.Width - 112, view.SafeAreaInsets.Top + 8, 96, 42);
        if (swap is not null)
            swap.Frame = new CGRect(16, view.SafeAreaInsets.Top + 8, 145, 42);
    }

    private static AVCaptureDevice? FindCamera(AVCaptureDevicePosition position) =>
        AVCaptureDevice.GetDefaultDevice(AVCaptureDeviceType.BuiltInWideAngleCamera, AVMediaTypes.Video, position);

    private void SwitchCamera()
    {
        if (finished || swap is null || !swap.Enabled)
            return;
        swap.Enabled = false;

        queue.DispatchAsync(() =>
        {
            bool switched = false;
            try
            {
                var position = input.Device.Position == AVCaptureDevicePosition.Front
                    ? AVCaptureDevicePosition.Back : AVCaptureDevicePosition.Front;
                using var device = FindCamera(position);
                if (device is not null)
                    switched = UseCamera(device);
            }
            catch (Exception error) { System.Diagnostics.Trace.WriteLine(error); }
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                if (finished)
                    return;
                swap.Enabled = true;
                hint.Text = switched ? "Наведите камеру на QR-код QR-моста" : "Не удалось переключить камеру.";
            });
        });
    }

    private bool UseCamera(AVCaptureDevice device)
    {
        var next = AVCaptureDeviceInput.FromDevice(device, out _);
        if (next is null)
            return false;

        session.BeginConfiguration();
        try
        {
            session.RemoveInput(input);
            if (!session.CanAddInput(next))
            {
                session.AddInput(input);
                return false;
            }

            try { session.AddInput(next); }
            catch
            {
                session.AddInput(input);
                throw;
            }
            input.Dispose();
            input = next;
            return true;
        }
        finally
        {
            session.CommitConfiguration();
            if (input != next)
                next.Dispose();
        }
    }

    private void ReadCode(string code)
    {
        if (Invitation.TryRead(code, out var invite))
            Finish(invite.Text);
        else
            hint.Text = "Это не QR-код QR-моста. Наведите камеру на приглашение.";
    }

    private void Finish(string? code)
    {
        if (finished)
            return;
        finished = true;

        queue.DispatchAsync(() =>
        {
            session.StopRunning();
            DispatchQueue.MainQueue.DispatchAsync(() =>
            {
                DismissViewController(true, () =>
                {
                    close.Dispose();
                    swap?.Dispose();
                    hint.Dispose();
                    preview.Dispose();
                    output.Dispose();
                    input.Dispose();
                    session.Dispose();
                    reader.Dispose();
                    queue.Dispose();
                    result.TrySetResult(code);
                });
            });
        });
    }

    private sealed class Reader(CameraView owner) : AVCaptureMetadataOutputObjectsDelegate
    {
        public override void DidOutputMetadataObjects(AVCaptureMetadataOutput captureOutput,
            AVMetadataObject[] metadata, AVCaptureConnection connection)
        {
            foreach (var item in metadata.OfType<AVMetadataMachineReadableCodeObject>())
            {
                if (item.StringValue is { } code)
                {
                    owner.ReadCode(code);
                    break;
                }
            }
        }
    }
}

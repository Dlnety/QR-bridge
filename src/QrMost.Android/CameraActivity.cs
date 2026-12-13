using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Hardware;
using Android.OS;
using Android.Views;
using Android.Widget;
using QrMost.App;
using QrMost.Core;
using Camera = Android.Hardware.Camera;

namespace QrMost.Mobile.AndroidHost;

[Activity(Theme = "@android:style/Theme.Material.NoActionBar", Exported = false,
    ScreenOrientation = ScreenOrientation.Portrait)]
public sealed class CameraActivity : Activity, ISurfaceHolderCallback, Camera.IPreviewCallback
{
    private const int PermissionRequest = 17;
    private Camera? camera;
    private ISurfaceHolder? surface;
    private TextView hint = null!;
    private int cameraId;
    private int width;
    private int height;
    private int decoding;
    private bool ready;
    private long nextFrame;

    protected override void OnCreate(Bundle? state)
    {
        base.OnCreate(state);
        try { ShowCamera(); }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn("QRMost", error.ToString());
            Fail("Не удалось открыть сканер. Можно выбрать изображение QR в приложении.");
        }
    }

    private void ShowCamera()
    {
        var (back, front) = FindCameras();
        cameraId = back ?? front ?? 0;
        var root = new FrameLayout(this);
        var preview = new SurfaceView(this);
        preview.Holder?.AddCallback(this);
        root.AddView(preview, new FrameLayout.LayoutParams(-1, -1));

        var close = new Button(this) { Text = "Закрыть" };
        close.Click += (_, _) => Finish();
        var top = new FrameLayout.LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.End);
        top.SetMargins(16, 24, 16, 0);
        root.AddView(close, top);

        if (back is int backId && front is int frontId)
        {
            var swap = new Button(this) { Text = "Передняя камера" };
            swap.Click += (_, _) =>
            {
                CloseCamera();
                cameraId = cameraId == backId ? frontId : backId;
                swap.Text = cameraId == backId ? "Передняя камера" : "Задняя камера";
                hint.Text = "Наведите камеру на QR-код QR-моста";
                nextFrame = 0;
                OpenCamera();
            };
            var position = new FrameLayout.LayoutParams(-2, -2, GravityFlags.Top | GravityFlags.Start);
            position.SetMargins(16, 24, 16, 0);
            root.AddView(swap, position);
        }

        hint = new TextView(this)
        {
            Text = "Наведите камеру на QR-код QR-моста",
            Gravity = GravityFlags.Center,
            TextSize = 17
        };
        hint.SetTextColor(Color.White);
        hint.SetBackgroundColor(Color.Argb(220, 17, 17, 17));
        hint.SetPadding(18, 24, 18, 24);
        root.AddView(hint, new FrameLayout.LayoutParams(-1, -2, GravityFlags.Bottom));
        SetContentView(root);

        if (CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
            RequestPermissions([Manifest.Permission.Camera], PermissionRequest);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != PermissionRequest)
            return;
        if (grantResults.FirstOrDefault(Permission.Denied) != Permission.Granted)
            Fail("Разрешите QR-мосту доступ к камере в настройках Android.");
        else
            OpenCamera();
    }

    protected override void OnResume()
    {
        base.OnResume();
        ready = true;
        OpenCamera();
    }

    protected override void OnPause()
    {
        ready = false;
        CloseCamera();
        base.OnPause();
    }

    public void SurfaceCreated(ISurfaceHolder holder)
    {
        surface = holder;
        OpenCamera();
    }

    public void SurfaceChanged(ISurfaceHolder holder, Format format, int surfaceWidth, int surfaceHeight) { }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        surface = null;
        CloseCamera();
    }

    private static (int? Back, int? Front) FindCameras()
    {
        int? back = null;
        int? front = null;
        for (int id = 0; id < Camera.NumberOfCameras; id++)
        {
            using var info = new Camera.CameraInfo();
            Camera.GetCameraInfo(id, info);
            if (info.Facing == CameraFacing.Back)
                back ??= id;
            else if (info.Facing == CameraFacing.Front)
                front ??= id;
        }
        return (back, front);
    }

    private int DisplayAngle()
    {
        using var info = new Camera.CameraInfo();
        Camera.GetCameraInfo(cameraId, info);
        int degrees = (int)(WindowManager?.DefaultDisplay?.Rotation ?? SurfaceOrientation.Rotation0) * 90;
        return info.Facing == CameraFacing.Front
            ? (720 - info.Orientation - degrees) % 360
            : (360 + info.Orientation - degrees) % 360;
    }

    private void OpenCamera()
    {
        if (!ready || IsFinishing || camera is not null || surface is null
            || CheckSelfPermission(Manifest.Permission.Camera) != Permission.Granted)
            return;

        try
        {
            camera = Camera.Open(cameraId) ?? throw new InvalidOperationException();
            using var options = camera.GetParameters() ?? throw new InvalidOperationException();
            var size = options.SupportedPreviewSizes?
                .Where(item => item.Width >= 640 && item.Width <= 1920)
                .OrderBy(item => Math.Abs(item.Width - 1280)).FirstOrDefault();
            if (size is not null)
                options.SetPreviewSize(size.Width, size.Height);
            if (options.SupportedFocusModes?.Contains(Camera.Parameters.FocusModeContinuousPicture) == true)
                options.FocusMode = Camera.Parameters.FocusModeContinuousPicture;
            camera.SetParameters(options);
            using var actual = camera.GetParameters() ?? throw new InvalidOperationException();
            var frame = actual.PreviewSize ?? throw new InvalidOperationException();
            width = frame.Width;
            height = frame.Height;
            camera.SetDisplayOrientation(DisplayAngle());
            camera.SetPreviewDisplay(surface);
            camera.SetPreviewCallback(this);
            camera.StartPreview();
        }
        catch (Exception error)
        {
            global::Android.Util.Log.Warn("QRMost", error.ToString());
            CloseCamera();
            Fail("Не удалось открыть камеру. Можно выбрать изображение QR в приложении.");
        }
    }

    public void OnPreviewFrame(byte[]? data, Camera? sender)
    {
        long now = System.Environment.TickCount64;
        var current = camera;
        int frameWidth = width;
        int frameHeight = height;
        long size = (long)frameWidth * frameHeight;
        if (data is null || current is null || frameWidth <= 0 || frameHeight <= 0
            || size > data.Length || now < nextFrame || Interlocked.Exchange(ref decoding, 1) != 0)
            return;

        nextFrame = now + 250;
        byte[] frame = data.AsSpan(0, (int)size).ToArray();
        _ = Task.Run(() =>
        {
            try
            {
                string? code = QrImageCode.ReadCamera(frame, frameWidth, frameHeight);
                if (code is not null)
                    RunOnUiThread(() =>
                    {
                        if (ReferenceEquals(camera, current))
                            ReadCode(code);
                    });
            }
            catch (Exception error) { global::Android.Util.Log.Warn("QRMost", error.ToString()); }
            finally { Interlocked.Exchange(ref decoding, 0); }
        });
    }

    private void ReadCode(string code)
    {
        if (!ready || IsFinishing)
            return;
        if (Invitation.TryRead(code, out var invite))
        {
            SetResult(Result.Ok, new Intent().PutExtra("invite", invite.Text));
            Finish();
        }
        else
            hint.Text = "Это не QR-код QR-моста. Наведите камеру на приглашение.";
    }

    private void CloseCamera()
    {
        var current = camera;
        camera = null;
        if (current is null)
            return;
        TryClose(() => current.SetPreviewCallback(null));
        TryClose(current.StopPreview);
        TryClose(current.Release);
        TryClose(current.Dispose);
    }

    private static void TryClose(Action close)
    {
        try { close(); }
        catch (Exception error) when (error is Java.Lang.RuntimeException or ObjectDisposedException)
        {
            global::Android.Util.Log.Warn("QRMost", error.ToString());
        }
    }

    private void Fail(string message)
    {
        SetResult(Result.Canceled, new Intent().PutExtra("error", message));
        Finish();
    }
}

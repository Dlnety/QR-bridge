using Android.App;
using Android.Runtime;
using Avalonia.Android;
using QrMost.App;

namespace QrMost.Mobile.AndroidHost;

[Application]
public sealed class AndroidApp(IntPtr reference, JniHandleOwnership ownership)
    : AvaloniaAndroidApplication<QrMost.App.App>(reference, ownership);


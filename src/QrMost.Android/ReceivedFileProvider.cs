using Android.App;
using Android.Content;

namespace QrMost.Mobile.AndroidHost;

[ContentProvider([Authority], Name = "org.qrmost.app.ReceivedFileProvider", Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/received_paths")]
public sealed class ReceivedFileProvider : AndroidX.Core.Content.FileProvider
{
    internal const string Authority = "org.qrmost.app.received";
}

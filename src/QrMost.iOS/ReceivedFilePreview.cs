using Foundation;
using QuickLook;

namespace QrMost.Mobile.IosHost;

internal static class ReceivedFilePreview
{
    internal static bool Open(string path)
    {
        var item = new Item(path);
        if (!QLPreviewController.CanPreviewItem(item))
            return false;

        var preview = new Preview(item);
        AppDelegate.TopController().PresentViewController(preview, true, null);
        return true;
    }

    private sealed class Preview : QLPreviewController
    {
        private readonly Source source;

        public Preview(Item item)
        {
            source = new Source(item);
            DataSource = source;
        }
    }

    private sealed class Source(Item item) : QLPreviewControllerDataSource
    {
        public override nint PreviewItemCount(QLPreviewController controller) => 1;
        public override IQLPreviewItem GetPreviewItem(QLPreviewController controller, nint index) => item;
    }

    private sealed class Item(string path) : QLPreviewItem
    {
        public override NSUrl PreviewItemUrl { get; } = NSUrl.FromFilename(path);
        public override string PreviewItemTitle { get; } = Path.GetFileName(path);
    }
}

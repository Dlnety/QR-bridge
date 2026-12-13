using PhotosUI;
using UIKit;

namespace QrMost.Mobile.IosHost;

internal static class PhotoPicker
{
    public static async Task<(string Name, Stream Data)?> PickAsync()
    {
        using var config = new PHPickerConfiguration
        {
            Filter = PHPickerFilter.ImagesFilter,
            SelectionLimit = 1,
            PreferredAssetRepresentationMode = PHPickerConfigurationAssetRepresentationMode.Current
        };
        var result = new TaskCompletionSource<(string, Stream)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var receiver = new Receiver(result);
        using var picker = new PHPickerViewController(config) { Delegate = receiver, ModalInPresentation = true };
        AppDelegate.TopController().PresentViewController(picker, true, null);
        return await result.Task;
    }

    private sealed class Receiver(TaskCompletionSource<(string, Stream)?> result) : PHPickerViewControllerDelegate
    {
        public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results)
        {
            var provider = results.FirstOrDefault()?.ItemProvider;
            picker.DismissViewController(true, null);
            if (provider is null)
            {
                result.TrySetResult(null);
                return;
            }

            string? type = provider.RegisteredTypeIdentifiers.FirstOrDefault(id => id != "com.apple.live-photo");
            if (type is null)
            {
                result.TrySetException(new IOException("Не удалось открыть выбранное фото."));
                return;
            }

            provider.LoadFileRepresentation(type, (url, error) =>
            {
                FileStream? copy = null;
                try
                {
                    if (url?.Path is not { } path)
                        throw new IOException(error?.LocalizedDescription ?? "Не удалось открыть фото.");

                    string? name = Path.GetFileName(provider.SuggestedName);
                    if (string.IsNullOrWhiteSpace(name))
                        name = "Фото";
                    if (!Path.HasExtension(name))
                        name += Path.GetExtension(path);

                    // Система держит исходный файл только до конца этого вызова.
                    string temp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".photo");
                    copy = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
                        65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                    using var input = File.OpenRead(path);
                    input.CopyTo(copy);
                    copy.Position = 0;
                    if (result.TrySetResult((name, copy)))
                        copy = null;
                }
                catch (Exception problem) { result.TrySetException(problem); }
                finally { copy?.Dispose(); }
            });
        }
    }
}


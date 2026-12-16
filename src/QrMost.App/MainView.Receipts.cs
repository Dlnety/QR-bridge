using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private Transfer? lastReceived;
    private bool showReceiptOnClose;

    private void UpdateReceipt(Transfer item)
    {
        if (!item.Incoming)
        {
            SentReceipt.IsVisible = item.Status is TransferStatus.Sending or TransferStatus.Completed;
            if (SentReceipt.IsVisible)
            {
                SentReceipt.Text = item.Kind switch
                {
                    TransferKind.Link => "Ссылка принята",
                    TransferKind.Text => "Текст принят",
                    _ => "Файл принят"
                };
            }
            return;
        }

        if (item.Status != TransferStatus.Completed)
            return;

        lastReceived = item;
        string label = item.Kind switch
        {
            TransferKind.Link => "Ссылка",
            TransferKind.Text => "Текст",
            _ => item.Name
        };
        ReceivedName.Text = label;
        string hint = $"Открыть: {(item.Kind == TransferKind.Text ? label : item.Name)}";
        ToolTip.SetTip(OpenReceivedButton, hint);
        AutomationProperties.SetName(OpenReceivedButton, hint);
        ReceivedBubble.IsVisible = DeviceArt.IsVisible;
        MoveReceivedBubble();
        if (Overlay.IsVisible)
        {
            showReceiptOnClose = true;
            Say("Передача получена. Открыть её можно с главного экрана.");
        }
        else if (ReceivedBubble.IsVisible)
            MainScroll.ScrollToHome();
    }

    private void ReceivedBubbleSizeChanged(object? sender, SizeChangedEventArgs args) => MoveReceivedBubble();

    private void MoveReceivedBubble()
    {
        if (!ReceivedBubble.IsVisible)
            return;
        double space = Math.Max(0, (PageBody.Bounds.Width - ReceivedBubble.Bounds.Width) / 2);
        ReceivedBubble.RenderTransform = new TranslateTransform(
            Math.Clamp(DeviceArt.LocalDeviceOffset, -space, space), Math.Max(0, DeviceArt.LocalDeviceTop - 12));
    }

    private async void OpenReceivedClick(object? sender, RoutedEventArgs args)
    {
        if (lastReceived is { } item)
            await TransferActionAsync(() => OpenTransferAsync(item, fromHistory: false));
    }

    private async Task OpenTransferAsync(Transfer item, bool fromHistory)
    {
        if (item.Kind == TransferKind.Text)
        {
            ShowText(item.Name, fromHistory);
            return;
        }

        if (item.Kind == TransferKind.Link)
        {
            if (!Uri.TryCreate(item.Name, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                || Top?.Launcher is not { } browser || !await browser.LaunchUriAsync(uri))
                Say("Не удалось открыть ссылку.");
            return;
        }

        if (item.SavedPath is not { } path || !File.Exists(path))
        {
            Say("Файл перемещён или удалён.");
            return;
        }

        bool opened = App.OpenReceivedFile is { } open
            ? open(path)
            : Top?.Launcher is { } launcher && await launcher.LaunchFileInfoAsync(new FileInfo(path));
        if (!opened)
            Say("На устройстве нет приложения для открытия этого файла.");
    }
}

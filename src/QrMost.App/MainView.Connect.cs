using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private BridgeConnection? connection;
    private CancellationTokenSource? pairing;
    private PairingHost? host;
    private bool readingQr;

    private async void HostClick(object? sender, RoutedEventArgs args)
    {
        if (pairing is not null || connection is not null || readingQr)
            return;

        using var cancel = new CancellationTokenSource();
        pairing = cancel;
        Say(null);
        try
        {
            var address = App.FindAddresses().FirstOrDefault();
            if (address is null)
            {
                Say("Подключитесь к локальной сети, затем попробуйте ещё раз.");
                return;
            }

            using var invite = new PairingHost(address);
            host = invite;
            QrImage.Matrix = QrImageCode.MakeMatrix(invite.Invitation.Text);

            HeroTitle.Text = "Сканируйте этот QR";
            ShowMode(invite: true);
            clock.Tick += UpdateTime;
            UpdateTime(null, EventArgs.Empty);
            clock.Start();

            Attach(await invite.WaitAsync(settings.DeviceName, settings.Folder, cancel.Token, LocalKind));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception error) { Say(Describe(error)); }
        finally
        {
            host = null;
            QrImage.Matrix = null;
            clock.Stop();
            clock.Tick -= UpdateTime;
            pairing = null;
            if (connection is null)
                ShowStart();
        }
    }

    private void UpdateTime(object? sender, EventArgs args)
    {
        if (host is null)
            return;
        var left = host.ExpiresAt - DateTimeOffset.UtcNow;
        if (left < TimeSpan.Zero)
            left = TimeSpan.Zero;
        EndpointText.Text = $"Действует ещё {left:mm\\:ss}";
    }

    private void JoinClick(object? sender, RoutedEventArgs args)
    {
        if (readingQr || pairing is not null || connection is not null)
            return;
        Say(null);
        ShowOverlay(JoinPanel, "Код приглашения");
        InviteInput.Focus();
    }

    private async void CameraClick(object? sender, RoutedEventArgs args)
    {
        if (App.ScanCamera is not { } scan || pairing is not null || connection is not null || readingQr)
            return;
        readingQr = true;
        Say(null);
        try
        {
            string? text = await scan();
            if (text is not null)
                await ConnectAsync(text);
        }
        catch (Exception error) { Say(Describe(error)); }
        finally { readingQr = false; }
    }

    private async void ReadQrClick(object? sender, RoutedEventArgs args)
    {
        if (Storage is not { } storage || pairing is not null || connection is not null || readingQr)
            return;
        readingQr = true;
        Say(null);
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите изображение QR",
                FileTypeFilter = [FilePickerFileTypes.ImageAll]
            });
            if (files.FirstOrDefault() is not { } picked)
                return;
            using (picked)
            await using (var input = await picked.OpenReadAsync())
            {
                string? code = await Task.Run(() => QrImageCode.Read(input));
                if (code is null)
                    Say("QR-код не найден. Попробуйте изображение без обрезки и бликов.");
                else
                    await ConnectAsync(code);
            }
        }
        catch (Exception error) { Say(Describe(error)); }
        finally { readingQr = false; }
    }

    private async void ConnectClick(object? sender, RoutedEventArgs args) =>
        await ConnectAsync(InviteInput.Text ?? "");

    private async Task ConnectAsync(string text)
    {
        if (pairing is not null || connection is not null)
            return;
        if (!Invitation.TryRead(text, out _))
        {
            Say("Это не QR-код QR-моста.");
            return;
        }

        using var cancel = new CancellationTokenSource();
        pairing = cancel;
        ManualConnectButton.IsEnabled = false;
        Say("Подключаемся…");
        try
        {
            Attach(await PairingClient.ConnectAsync(text, settings.DeviceName, settings.Folder, cancel.Token, LocalKind));
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { Say(null); }
        catch (Exception error) { Say(Describe(error)); }
        finally
        {
            pairing = null;
            ManualConnectButton.IsEnabled = true;
        }
    }

    private void Attach(BridgeConnection current)
    {
        connection = current;
        current.TransferChanged += TransferChanged;
        current.DrawingChanged += DrawingChanged;
        HeroTitle.Text = "Устройства подключены";
        DeviceArt.SetPeer(current.PeerName, current.PeerDevice);
        if (JoinPanel.IsVisible)
            HideOverlay();
        InviteInput.Text = "";
        ShowMode(connected: true);
        Say(null);
        current.Start();
        _ = WatchAsync(current);
    }

    private async Task WatchAsync(BridgeConnection current)
    {
        await current.Closed;
        current.TransferChanged -= TransferChanged;
        current.DrawingChanged -= DrawingChanged;
        if (connection == current)
        {
            connection = null;
            ResetDrawing();
            DeviceArt.Release();
            ShowStart();
            Say("Подключение завершено.");
        }
    }

    private void TransferChanged(object? sender, TransferEventArgs args) =>
        Dispatcher.UIThread.Post(() => UpdateTransfer(args.Transfer));

    private void ShowStart()
    {
        HeroTitle.Text = "Подключите устройство";
        ShowMode();
    }

    private void ShowMode(bool invite = false, bool connected = false)
    {
        StartButtons.IsVisible = !invite && !connected;
        InviteButtons.IsVisible = invite;
        PeerButtons.IsVisible = connected;
        HandTarget.IsVisible = connected;
        DropArea.IsVisible = connected && !Mobile;
        DeviceArt.IsVisible = !invite;
        ReceivedBubble.IsVisible = !invite && lastReceived is not null;
        QrPanel.IsVisible = invite;
        if (!connected)
        {
            SentReceipt.IsVisible = false;
            LinkPanel.IsVisible = false;
            LinkInput.Text = "";
        }
        RefreshSendButtons();
    }

    private async void CopyInviteClick(object? sender, RoutedEventArgs args)
    {
        try
        {
            if (host is { } invite)
                await CopyAsync(invite.Invitation.Text, "Код приглашения скопирован.");
        }
        catch (Exception error) { Say(Describe(error)); }
    }

    private async void SaveQrClick(object? sender, RoutedEventArgs args)
    {
        if (QrImage.Matrix is not { } code || !SaveQrButton.IsEnabled)
            return;

        SaveQrButton.IsEnabled = false;
        try
        {
            byte[] png = await Task.Run(() => QrImageCode.Draw(code));
            if (App.SaveQrImage is { } save)
            {
                if (await save(png))
                    Say("QR-код сохранён.");
                return;
            }

            if (Storage is not { } storage)
                return;
            using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Сохранить QR-код",
                SuggestedFileName = "qr-most",
                DefaultExtension = "png",
                FileTypeChoices = [FilePickerFileTypes.ImagePng]
            });
            if (file is null)
                return;
            await using (var output = await file.OpenWriteAsync())
            {
                if (output.CanSeek)
                    output.SetLength(0);
                await output.WriteAsync(png);
            }
            Say("QR-код сохранён.");
        }
        catch (Exception error) { Say(Describe(error)); }
        finally { SaveQrButton.IsEnabled = true; }
    }

    private void MoveHandTarget(object? sender, SizeChangedEventArgs args)
    {
        HandTarget.RenderTransform = new TranslateTransform(0, DeviceArt.JoinedHandOffset);
        MoveReceivedBubble();
    }

    private async void HandsDoubleTapped(object? sender, TappedEventArgs args)
    {
        if (!DeviceArt.HandsJoined)
            return;
        args.Handled = true;
        await DisconnectAsync();
    }

    private async void DisconnectClick(object? sender, RoutedEventArgs args) => await DisconnectAsync();

    private async Task DisconnectAsync()
    {
        pairing?.Cancel();
        if (connection is { } current)
            await current.DisposeAsync();
    }
}

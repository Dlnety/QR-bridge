using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView : UserControl
{
    private static readonly bool Mobile = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();
    private static readonly DeviceKind LocalKind = Mobile ? DeviceKind.Phone : DeviceKind.Laptop;
    private readonly ObservableCollection<TransferRow> active = [];
    private readonly ObservableCollection<TransferRow> history = [];
    private readonly SemaphoreSlim saveLock = new(1);
    private readonly string appFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QR-Most");
    private readonly string defaultFolder;
    private AppSettings settings;
    private Guid? offerId;

    private TopLevel? Top => TopLevel.GetTopLevel(this);
    private IStorageProvider? Storage => Top?.StorageProvider;
    private string StatePath => Path.Combine(appFolder, "state.json");

    public MainView()
    {
        defaultFolder = Mobile
            ? Path.Combine(appFolder, "received")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "QR-мост");
        settings = AppState.Empty(defaultFolder).Settings;
        InitializeComponent();
        AddDrawingPalette();
        DeviceArt.LocalPositionChanged += MoveReceivedBubble;
        DrawingPad.LineAdded += QueueLine;
        DrawingPad.ViewportRequested += QueueViewport;
        drawingTimer.Tick += SendDrawing;
        ApplyViewport(DrawingViewport.Normal);
        ActiveRows.ItemsSource = active;
        HistoryRows.ItemsSource = history;
        CameraButton.IsVisible = App.ScanCamera is not null;
        if (!CameraButton.IsVisible)
        {
            HostButton.Classes.Remove("outline");
            HostButton.Classes.Add("primary");
        }
        DeviceArt.SetLocal(settings.DeviceName, LocalKind);
        FolderPanel.IsVisible = !Mobile;
        PhotoButton.IsVisible = Mobile;

        if (Mobile)
            AddHandler(KeyDownEvent, KeyPressed, RoutingStrategies.Tunnel);
        else
        {
            DragDrop.SetAllowDrop(HeroCard, true);
            HeroCard.AddHandler(DragDrop.DragEnterEvent, DragOver);
            HeroCard.AddHandler(DragDrop.DragOverEvent, DragOver);
            HeroCard.AddHandler(DragDrop.DragLeaveEvent, DragLeave);
            HeroCard.AddHandler(DragDrop.DropEvent, Drop);
        }
        Loaded += Load;
        DetachedFromVisualTree += CloseView;
    }

    private async void Load(object? sender, RoutedEventArgs args)
    {
        Loaded -= Load;
        try
        {
            if (File.Exists(StatePath))
            {
                await using var file = File.OpenRead(StatePath);
                SetState(await StateStore.ReadAsync(file));
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or InvalidDataException or System.Text.Json.JsonException)
        {
            Say("Не удалось открыть сохранённое состояние. Используются обычные настройки.");
        }
    }

    private void CloseView(object? sender, VisualTreeAttachmentEventArgs args)
    {
        clock.Stop();
        ResetDrawing();
        pairing?.Cancel();
        if (connection is { } current)
            _ = current.DisposeAsync();
    }

    private void Resize(object? sender, SizeChangedEventArgs args)
    {
        double width = args.NewSize.Width;
        double height = args.NewSize.Height;
        bool narrow = width < 550;
        HeroTitle.FontSize = narrow ? 27 : 38;
        DeviceArt.Height = narrow ? 208 : Math.Clamp(height * 0.34, 214, 320);
        PageBody.Margin = new Thickness(narrow ? 12 : 24, 12, narrow ? 12 : 24, 20);
        Header.Margin = narrow ? new Thickness(16, 12) : new Thickness(40, 28);
        Bottom.Margin = narrow ? new Thickness(16, 8, 16, 14) : new Thickness(40, 8, 40, 28);

        double codeSize = Mobile ? Math.Min(width - 24, 720) : Math.Clamp(height * 0.45, 205, 380);
        if (Mobile && width > height)
            codeSize = Math.Min(codeSize, height - 90);
        QrImage.Width = QrImage.Height = Math.Max(0, codeSize);
        ResizeDrawing(width, height);
    }

    internal void KeyPressed(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F1 && !Overlay.IsVisible)
            ShowOverlay(HelpPanel, "Справка");
        else if (args.Key == Key.Escape && Overlay.IsVisible)
            CloseOverlayClick(null, new RoutedEventArgs());
        else if (args.Key == Key.Escape && host is not null)
            pairing?.Cancel();
        else if (args.Key == Key.Escape && LinkPanel.IsVisible)
            CancelLinkClick(null, new RoutedEventArgs());
        else if (!Overlay.IsVisible && (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            && args.Key == Key.O && SendButton.IsEnabled && connection is not null)
            FileClick(null, new RoutedEventArgs());
        else if (!Overlay.IsVisible && (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0
            && args.Key == Key.L && LinkButton.IsEnabled && connection is not null)
            LinkClick(null, new RoutedEventArgs());
        else
            return;

        args.Handled = true;
    }

    private void SetState(AppState state)
    {
        settings = Mobile ? state.Settings with { Folder = defaultFolder } : state.Settings;
        DeviceArt.SetLocal(settings.DeviceName, LocalKind);
        history.Clear();
        foreach (Transfer item in state.History)
            history.Add(new TransferRow(item));
        EmptyHistory.IsVisible = history.Count == 0;
    }

    private AppState GetState()
    {
        var items = active.Concat(history).Select(row => row.Item).Take(StateStore.HistoryLimit).ToList();
        return new AppState(1, settings, items);
    }

    private async Task SaveLocalAsync()
    {
        AppState state = GetState();
        await saveLock.WaitAsync();
        try { await StateStore.SaveAsync(StatePath, state); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Say("Не удалось записать настройки и историю.");
        }
        finally { saveLock.Release(); }
    }

    private void UpdateTransfer(Transfer item)
    {
        int index = -1;
        for (int i = 0; i < active.Count; i++)
        {
            if (active[i].Item.Id == item.Id && active[i].Item.Incoming == item.Incoming)
            {
                index = i;
                break;
            }
        }

        bool isNew = index < 0;
        if (item.IsActive && isNew)
            active.Add(new TransferRow(item));
        else if (item.IsActive)
            active[index].Update(item);
        else
        {
            if (!isNew)
                active.RemoveAt(index);
            history.Insert(0, new TransferRow(item));
            if (history.Count > StateStore.HistoryLimit)
                history.RemoveAt(history.Count - 1);

            if (!item.Incoming && (fileId is null || item.Id == fileId))
                CloseFile();
        }

        Transfer? offer = active.Select(row => row.Item)
            .FirstOrDefault(row => row.Incoming && row.Status == TransferStatus.Waiting);
        offerId = offer?.Id;
        if (offer is not null)
        {
            OfferTitle.Text = offer.Kind == TransferKind.Text ? "Текстовое сообщение" : offer.Name;
            OfferDetails.Text = offer.Kind switch
            {
                TransferKind.Text => $"{offer.Name.Length} симв.",
                TransferKind.Link => "Ссылка",
                _ => TransferRow.FormatSize(offer.Size)
            };
        }

        OfferPanel.IsVisible = offer is not null;
        ActivePanel.IsVisible = active.Any(row => row.ShowInList);
        HeroTitle.IsVisible = active.Count == 0;
        var files = active.Where(row => row.ShowProgress).Select(row => row.Item);
        DeviceArt.SetTransfers(connection is not null && files.Any(item => !item.Incoming),
            connection is not null && files.Any(item => item.Incoming));
        if (offer is not null && item.Id == offer.Id && isNew)
            OfferPanel.BringIntoView();
        EmptyHistory.IsVisible = history.Count == 0;
        RefreshSendButtons();
        if (isNew || !item.IsActive)
            _ = SaveLocalAsync();
        UpdateReceipt(item);
    }

    private void RefreshSendButtons()
    {
        bool canSend = connection is not null && !preparingFile && !active.Any(row => !row.Item.Incoming);
        SendButton.IsEnabled = canSend;
        LinkButton.IsEnabled = canSend;
        TextButton.IsEnabled = canSend;
        PhotoButton.IsEnabled = canSend;
        DropArea.IsEnabled = canSend;
        if (!canSend)
            ShowDrag(false);
    }

    private void Say(string? message)
    {
        var notice = Overlay.IsVisible ? OverlayNotice : Notice;
        notice.Text = message;
        notice.IsVisible = !string.IsNullOrEmpty(message);
    }

    private static string Describe(Exception error) => error switch
    {
        OperationCanceledException => "Операция отменена.",
        TimeoutException => error.Message,
        ArgumentException or InvalidOperationException or InvalidDataException => error.Message,
        System.Net.Sockets.SocketException => "Устройство недоступно. Проверьте локальную сеть и создайте новый QR-код.",
        System.Security.Authentication.AuthenticationException => "Не удалось подтвердить устройство. Создайте новый QR-код.",
        EndOfStreamException => "Приглашение недействительно или больше не действует.",
        UnauthorizedAccessException => "Система не разрешила доступ к файлу или камере.",
        _ => "Операция не выполнена. " + error.Message
    };

    private async Task CopyAsync(string text, string notice)
    {
        if (Top?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            Say(notice);
        }
    }
}

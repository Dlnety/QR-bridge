using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private string? pickedFolder;
    private static readonly FilePickerFileType StateType = new("Состояние QR-моста")
    {
        Patterns = ["*.json"],
        AppleUniformTypeIdentifiers = ["public.json"],
        MimeTypes = ["application/json"]
    };

    private void SettingsClick(object? sender, RoutedEventArgs args)
    {
        DeviceInput.Text = settings.DeviceName;
        FolderText.Text = pickedFolder = settings.Folder;
        ShowOverlay(SettingsPanel, "Настройки");
    }

    private void HistoryClick(object? sender, RoutedEventArgs args) => ShowOverlay(HistoryPanel, "История");

    private void ShowOverlay(Control panel, string title)
    {
        OverlayTitle.Text = title;
        SettingsPanel.IsVisible = panel == SettingsPanel;
        HelpPanel.IsVisible = panel == HelpPanel;
        JoinPanel.IsVisible = panel == JoinPanel;
        HistoryPanel.IsVisible = HistoryMenu.IsVisible = panel == HistoryPanel;
        ReadTextPanel.IsVisible = panel == ReadTextPanel;
        DrawingPanel.IsVisible = panel == DrawingPanel;
        OverlayNotice.IsVisible = false;
        MainSurface.IsEnabled = false;
        Overlay.IsVisible = true;
    }

    private void CloseOverlayClick(object? sender, RoutedEventArgs args)
    {
        if (JoinPanel.IsVisible)
            pairing?.Cancel();
        if (ReadTextPanel.IsVisible && returnToHistory)
        {
            HistoryClick(sender, args);
            return;
        }
        HideOverlay();
    }

    private void HideOverlay()
    {
        DrawingPad.ReleasePointer();
        JoinPanel.IsVisible = false;
        ReadTextPanel.IsVisible = DrawingPanel.IsVisible = false;
        Overlay.IsVisible = false;
        MainSurface.IsEnabled = true;
        if (showReceiptOnClose && ReceivedBubble.IsVisible)
        {
            showReceiptOnClose = false;
            MainScroll.ScrollToHome();
        }
    }

    private async void FolderClick(object? sender, RoutedEventArgs args)
    {
        if (Storage is not { CanPickFolder: true } storage)
        {
            Say("Системный диалог выбора папки недоступен.");
            return;
        }
        try
        {
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Папка для файлов" });
            using var folder = folders.FirstOrDefault();
            if (folder?.TryGetLocalPath() is { } path)
                FolderText.Text = pickedFolder = path;
            else if (folder is not null)
                Say("Выберите папку на этом устройстве.");
        }
        catch (Exception error) { Say(Describe(error)); }
    }

    private async void SaveSettingsClick(object? sender, RoutedEventArgs args)
    {
        string name = (DeviceInput.Text ?? "").Trim();
        if (name.Length == 0 || name.Any(char.IsControl))
        {
            Say("Введите имя устройства.");
            return;
        }

        settings = new AppSettings(name, pickedFolder ?? settings.Folder);
        DeviceArt.SetLocal(name, LocalKind);
        HideOverlay();
        await SaveLocalAsync();
    }

    private async void ExportClick(object? sender, RoutedEventArgs args)
    {
        if (Storage is not { } storage)
            return;
        try
        {
            using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Сохранить состояние",
                SuggestedFileName = "qr-most-state.json",
                DefaultExtension = "json",
                FileTypeChoices = [StateType]
            });
            if (file is null)
                return;
            AppState state = GetState();
            // Приглашения и локальные пути принятых файлов не попадают в экспорт.
            state = state with { History = state.History.Select(item => item with { SavedPath = null }).ToList() };
            await using (var output = await file.OpenWriteAsync())
            {
                if (output.CanSeek)
                    output.SetLength(0);
                await StateStore.WriteAsync(output, state);
            }
            Say("Файл состояния сохранён.");
        }
        catch (Exception error) { Say(Describe(error)); }
    }

    private async void ImportClick(object? sender, RoutedEventArgs args)
    {
        if (Storage is not { } storage)
            return;
        if (connection is not null || pairing is not null)
        {
            Say("Сначала завершите подключение.");
            return;
        }

        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Загрузить состояние",
                FileTypeFilter = [StateType]
            });
            using var file = files.FirstOrDefault();
            if (file is null)
                return;
            await using var input = await file.OpenReadAsync();
            var state = await StateStore.ReadAsync(input, imported: true, fallbackFolder: defaultFolder);
            SetState(state);
            HideOverlay();
            Say("Настройки и история восстановлены.");
            await SaveLocalAsync();
        }
        catch (Exception error) { Say(Describe(error)); }
    }


}

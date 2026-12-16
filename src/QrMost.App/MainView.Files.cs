using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using QrMost.Core;

namespace QrMost.App;

public sealed partial class MainView
{
    private bool preparingFile;
    private IDisposable? sendingFile;
    private Stream? fileStream;
    private Guid? fileId;
    private bool CanDropFile => connection is not null && SendButton.IsEnabled && !Overlay.IsVisible;

    private async void FileClick(object? sender, RoutedEventArgs args)
    {
        if (Storage is not { } storage || connection is null || preparingFile || !SendButton.IsEnabled)
            return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите файл для отправки"
            });
            if (files.FirstOrDefault() is { } file)
                await SendFileAsync(file);
        }
        catch (Exception error) { Say(Describe(error)); }
    }

    private void DragOver(object? sender, DragEventArgs args)
    {
        bool canDrop = CanDropFile && args.DataTransfer.Contains(DataFormat.File)
            && (args.DragEffects & DragDropEffects.Copy) != 0;
        args.DragEffects = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
        ShowDrag(canDrop);
        args.Handled = true;
    }

    private void DragLeave(object? sender, DragEventArgs args) => ShowDrag(false);

    private void ShowDrag(bool isDragging)
    {
        DropArea.Classes.Set("dragging", isDragging);
        DropHint.Text = isDragging ? "Отпустите файл" : "Перетащите файл сюда";
    }

    private async void Drop(object? sender, DragEventArgs args)
    {
        args.Handled = true;
        ShowDrag(false);
        if (!CanDropFile || !args.DataTransfer.Contains(DataFormat.File))
        {
            args.DragEffects = DragDropEffects.None;
            return;
        }

        var files = args.DataTransfer.TryGetFiles() ?? [];
        if (files.Length == 1 && files[0] is IStorageFile file)
        {
            args.DragEffects = DragDropEffects.Copy;
            await SendFileAsync(file);
        }
        else
        {
            args.DragEffects = DragDropEffects.None;
            foreach (IStorageItem item in files)
                item.Dispose();
            Say("Перетащите один файл за раз.");
        }
    }

    private async void PhotoClick(object? sender, RoutedEventArgs args)
    {
        if (!PhotoButton.IsEnabled)
            return;
        try
        {
            if (App.PickPhoto is { } pick)
            {
                if (await pick() is { } photo)
                    await SendFileAsync(photo.Name, () => Task.FromResult(photo.Data), photo.Data);
            }
            else if (Storage is { } storage)
            {
                var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Выберите фото",
                    FileTypeFilter = [FilePickerFileTypes.ImageAll]
                });
                if (files.FirstOrDefault() is { } file)
                    await SendFileAsync(file);
            }
        }
        catch (Exception error) { Say(Describe(error)); }
    }

    private Task SendFileAsync(IStorageFile file) => SendFileAsync(file.Name, file.OpenReadAsync, file);

    private async Task SendFileAsync(string name, Func<Task<Stream>> open, IDisposable owner)
    {
        if (connection is not { } current || preparingFile || !SendButton.IsEnabled)
        {
            owner.Dispose();
            return;
        }

        preparingFile = true;
        RefreshSendButtons();
        Stream? source = null;
        try
        {
            source = await open();
            if (!source.CanSeek)
            {
                Say("Подготавливаем файл…");
                Directory.CreateDirectory(appFolder);
                string temp = Path.Combine(appFolder, Guid.NewGuid().ToString("N") + ".send");
                var copy = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read,
                    65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
                try
                {
                    await source.CopyToAsync(copy);
                    await source.DisposeAsync();
                }
                catch
                {
                    await copy.DisposeAsync();
                    throw;
                }
                copy.Position = 0;
                source = copy;
            }

            if (connection != current)
                throw new InvalidOperationException("Подключение завершилось. Подключитесь снова.");

            Stream ready = source;
            sendingFile = owner;
            fileStream = ready;
            Guid id = await current.SendFileAsync(name, ready.Length,
                _ => Task.FromResult(ready));
            if (sendingFile == owner)
                fileId = id;
            Say(null);
        }
        catch (Exception error)
        {
            if (sendingFile == owner)
                CloseFile();
            else
            {
                source?.Dispose();
                owner.Dispose();
            }
            Say(Describe(error));
        }
        finally
        {
            preparingFile = false;
            RefreshSendButtons();
        }
    }

    private void CloseFile()
    {
        try { fileStream?.Dispose(); } catch (IOException) { }
        sendingFile?.Dispose();
        fileStream = null;
        sendingFile = null;
        fileId = null;
    }

    private bool writingText;
    private bool returnToHistory;

    private void LinkClick(object? sender, RoutedEventArgs args) => OpenMessageEditor(text: false);

    private void TextClick(object? sender, RoutedEventArgs args)
    {
        if (connection is { SupportsText: true })
            OpenMessageEditor(text: true);
        else
            Say("Обновите QR-мост на втором устройстве.");
    }

    private void OpenMessageEditor(bool text)
    {
        if (!LinkPanel.IsVisible || writingText != text)
            LinkInput.Text = "";
        writingText = text;
        MessageTitle.Text = text ? "Отправить текст" : "Отправить ссылку";
        LinkInput.PlaceholderText = text ? "Введите сообщение" : "https://";
        LinkInput.AcceptsReturn = text;
        LinkInput.TextWrapping = text ? Avalonia.Media.TextWrapping.Wrap : Avalonia.Media.TextWrapping.NoWrap;
        LinkInput.MinHeight = text ? 96 : 44;
        AutomationProperties.SetName(LinkInput, text ? "Текст сообщения" : "Адрес ссылки");
        LinkPanel.IsVisible = true;
        LinkInput.Focus();
        LinkPanel.BringIntoView();
        Say(null);
    }

    private void CancelLinkClick(object? sender, RoutedEventArgs args) => LinkPanel.IsVisible = false;

    private async void SendLinkClick(object? sender, RoutedEventArgs args)
    {
        if (connection is not { } current || !LinkButton.IsEnabled || sender is not Button button)
            return;
        button.IsEnabled = false;
        try
        {
            string value = LinkInput.Text ?? "";
            if (writingText)
                await current.SendTextAsync(value);
            else
                await current.SendLinkAsync(value);
            LinkInput.Text = "";
            LinkPanel.IsVisible = false;
            Say(null);
        }
        catch (Exception error) { Say(Describe(error)); }
        finally { button.IsEnabled = true; }
    }

    private async void AcceptClick(object? sender, RoutedEventArgs args)
    {
        if (connection is { } current && offerId is Guid id)
            await TransferActionAsync(() => current.AcceptAsync(id, settings.Folder));
    }

    private async void DeclineClick(object? sender, RoutedEventArgs args)
    {
        if (connection is { } current && offerId is Guid id)
            await TransferActionAsync(() => current.DeclineAsync(id));
    }

    private async void CancelTransferClick(object? sender, RoutedEventArgs args)
    {
        if (connection is { } current && sender is Button { DataContext: TransferRow item })
            await TransferActionAsync(() => current.CancelAsync(item.Item.Id));
    }

    private async Task TransferActionAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception error) { Say(Describe(error)); }
    }

    private async void CopyLinkClick(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TransferRow { CanOpenLink: true } row })
            await TransferActionAsync(() => CopyAsync(row.Name, "Ссылка скопирована."));
    }

    private void ReadTextClick(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TransferRow { CanReadText: true } row })
            ShowText(row.Item.Name, fromHistory: true);
    }

    private void ShowText(string text, bool fromHistory)
    {
        returnToHistory = fromHistory;
        ReadText.Text = text;
        ShowOverlay(ReadTextPanel, "Текстовое сообщение");
    }

    private async void CopyTextClick(object? sender, RoutedEventArgs args) =>
        await TransferActionAsync(() => CopyAsync(ReadText.Text ?? "", "Текст скопирован."));

    private async void OpenLinkClick(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TransferRow { CanOpenLink: true } row })
            await TransferActionAsync(() => OpenTransferAsync(row.Item, fromHistory: true));
    }

    private async void SaveCopyClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: TransferRow { CanSave: true } row }
            || row.Item.SavedPath is not { } path || Storage is not { } storage)
            return;

        try
        {
            if (!File.Exists(path))
            {
                Say("Файл перемещён или удалён.");
                return;
            }

            using var picked = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = Path.GetFileName(path),
                Title = "Сохранить копию"
            });
            if (picked is null)
                return;
            var target = picked.TryGetLocalPath();
            if (target is not null && Path.GetFullPath(target).Equals(Path.GetFullPath(path),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                Say("Файл уже находится в этой папке.");
                return;
            }

            await using var input = File.OpenRead(path);
            await using (var output = await picked.OpenWriteAsync())
            {
                if (output.CanSeek)
                    output.SetLength(0);
                await input.CopyToAsync(output);
            }
            Say("Копия сохранена.");
        }
        catch (Exception error) { Say(Describe(error)); }
    }
}


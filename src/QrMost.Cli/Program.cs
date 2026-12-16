using System.Collections.Concurrent;
using System.Net;
using QrMost.Core;

namespace QrMost.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.InputEncoding = System.Text.Encoding.UTF8;
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            ShowHelp();
            return 0;
        }

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, key) =>
        {
            key.Cancel = true;
            stop.Cancel();
        };

        try
        {
            if (args[0] == "history" && args.Length == 2)
            {
                await using var file = File.OpenRead(args[1]);
                var state = await StateStore.ReadAsync(file, imported: true, fallbackFolder: Environment.CurrentDirectory);
                foreach (Transfer item in state.History)
                    Console.WriteLine($"{item.Time.ToLocalTime():dd.MM HH:mm}  {Mark(item)}  {item.Name}  {Status(item.Status)}");
                return 0;
            }

            Options options = Options.Read(args);
            await using BridgeConnection connection = await ConnectAsync(options, stop.Token);
            var active = new ConcurrentDictionary<Guid, Transfer>();
            string folder = options.Folder;
            connection.TransferChanged += (sender, change) =>
            {
                Transfer item = change.Transfer;
                if (item.IsActive)
                    active[item.Id] = item;
                else
                    active.TryRemove(item.Id, out _);
                ShowTransfer(item);
            };

            Console.WriteLine($"Подключено устройство «{connection.PeerName}». Папка приёма {folder}");
            Console.WriteLine("Команды: send <путь>, link <URL>, text <сообщение>, accept, decline, cancel send, cancel receive, quit.");
            connection.Start();

            if (options.File is not null)
                await SendFileAsync(connection, options.File);
            if (options.Link is not null)
                await connection.SendLinkAsync(options.Link);
            if (options.Text is not null)
                await connection.SendTextAsync(options.Text);

            Task commands = Task.Run(() => ReadCommandsAsync(connection, active));
            await Task.WhenAny(commands, connection.Closed).WaitAsync(stop.Token);
            if (commands.IsCompleted)
                await commands;
            return 0;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return 130;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static async Task<BridgeConnection> ConnectAsync(Options options, CancellationToken stop)
    {
        if (options.Code is not null)
            return await PairingClient.ConnectAsync(options.Code, options.Name, options.Folder, stop, drawing: false);

        IPAddress address = options.Address ?? Invitation.FindAddresses().FirstOrDefault()
            ?? throw new InvalidOperationException("Подключитесь к локальной сети или укажите адрес через --ip.");
        using var host = new PairingHost(address);
        Console.WriteLine("Скопируйте код в приложение или передайте его команде join:");
        Console.WriteLine(host.Invitation.Text);
        Console.WriteLine("Код действует три минуты. Ctrl+C завершает ожидание.");
        return await host.WaitAsync(options.Name, options.Folder, stop, drawing: false);
    }

    private static async Task ReadCommandsAsync(BridgeConnection connection, ConcurrentDictionary<Guid, Transfer> active)
    {
        while (await Console.In.ReadLineAsync() is { } line)
        {
            var words = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                continue;
            string command = words[0].ToLowerInvariant();
            string value = words.Length == 2 ? words[1].Trim().Trim('"') : "";
            Transfer? incoming = active.Values.FirstOrDefault(item => item.Incoming);
            Transfer? outgoing = active.Values.FirstOrDefault(item => !item.Incoming);
            try
            {
                switch (command)
                {
                    case "quit":
                        return;
                    case "send":
                        await SendFileAsync(connection, value);
                        break;
                    case "link":
                        await connection.SendLinkAsync(value);
                        break;
                    case "text":
                        await connection.SendTextAsync(words.Length == 2 ? words[1] : "");
                        break;
                    case "accept" when incoming?.Status == TransferStatus.Waiting:
                        await connection.AcceptAsync(incoming.Id);
                        break;
                    case "decline" when incoming?.Status == TransferStatus.Waiting:
                        await connection.DeclineAsync(incoming.Id);
                        break;
                    case "cancel" when value == "receive" && incoming is not null:
                        await connection.CancelAsync(incoming.Id);
                        break;
                    case "cancel" when value == "send" && outgoing is not null:
                        await connection.CancelAsync(outgoing.Id);
                        break;
                    default:
                        Console.WriteLine("Команда недоступна. Введите send, link, text, accept, decline, cancel send, cancel receive или quit.");
                        break;
                }
            }
            catch (Exception error) { Console.Error.WriteLine(error.Message); }
        }
        // После закрытия ввода оставляем сессию доступной для второй стороны.
        await connection.Closed;
    }

    private static Task<Guid> SendFileAsync(BridgeConnection connection, string path)
    {
        var file = new FileInfo(path);
        return connection.SendFileAsync(file.Name, file.Length, _ => Task.FromResult<Stream>(file.OpenRead()));
    }

    private static void ShowTransfer(Transfer item)
    {
        string action = item is { Incoming: true, Status: TransferStatus.Waiting } ? "  Введите accept или decline." : "";
        string size = item.Kind == TransferKind.File ? $"  {item.Bytes}/{item.Size} Б" : "";
        string path = item.SavedPath is null ? "" : $"  {item.SavedPath}";
        string name = item.Kind == TransferKind.Text && item.Status != TransferStatus.Completed
            ? $"Текстовое сообщение ({item.Name.Length} симв.)" : item.Name;
        Console.WriteLine($"{Mark(item)} {name}  {Status(item.Status)}{size}{path}{action}");
    }

    private static string Mark(Transfer item) => item.Incoming ? "↓" : "↑";

    private static string Status(TransferStatus status) => status switch
    {
        TransferStatus.Waiting => "ожидает подтверждения",
        TransferStatus.Sending => "в процессе",
        TransferStatus.Cancelling => "отмена",
        TransferStatus.Completed => "готово",
        TransferStatus.Declined => "отклонена",
        TransferStatus.Cancelled => "отменена",
        TransferStatus.Interrupted => "прервана",
        _ => "ошибка"
    };

    private static void ShowHelp() => Console.WriteLine("""
        QR-мост — прямой обмен в локальной сети

        QrMost.Cli host [--ip IPv4] [--name ИМЯ] [--folder ПАПКА]
        QrMost.Cli join "КОД" [--name ИМЯ] [--folder ПАПКА] [--file ПУТЬ | --link URL | --text ТЕКСТ]
        QrMost.Cli history ПУТЬ_К_ФАЙЛУ_СОСТОЯНИЯ

        После подключения:
          send <путь>      предложить файл получателю
          link <URL>       предложить ссылку
          text <текст>     предложить текстовое сообщение
          accept          принять входящую передачу
          decline         отклонить её
          cancel send     отменить отправку
          cancel receive  отменить получение
          quit            отключиться
        """);

    private sealed record Options(string? Code, IPAddress? Address, string Name, string Folder,
        string? File, string? Link, string? Text)
    {
        public static Options Read(string[] args)
        {
            string? code = null;
            int first = 1;
            if (args[0] == "join")
            {
                if (args.Length < 2)
                    throw new ArgumentException("Для join требуется код приглашения.");
                code = args[1];
                first = 2;
            }
            else if (args[0] != "host")
                throw new ArgumentException("Введите host, join, history или --help.");

            string folder = Path.GetFullPath("./received");
            string name = AppState.Empty(folder).Settings.DeviceName;
            IPAddress? address = null;
            string? file = null;
            string? link = null;
            string? text = null;
            for (int i = first; i < args.Length; i += 2)
            {
                if (i + 1 == args.Length)
                    throw new ArgumentException($"Для параметра {args[i]} требуется значение.");

                string value = args[i + 1];
                switch (args[i])
                {
                    case "--folder": folder = Path.GetFullPath(value); break;
                    case "--name": name = value; break;
                    case "--file": file = value; break;
                    case "--link": link = value; break;
                    case "--text": text = value; break;
                    case "--ip" when code is null && IPAddress.TryParse(value, out var item):
                        address = item;
                        break;
                    default: throw new ArgumentException($"Проверьте параметр {args[i]}.");
                }
            }

            if (new[] { file, link, text }.Count(value => value is not null) > 1)
                throw new ArgumentException("Выберите один параметр из --file, --link и --text.");
            return new Options(code, address, name, folder, file, link, text);
        }
    }
}


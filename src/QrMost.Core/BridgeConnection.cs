using System.Net.Security;
using System.Net.Sockets;

namespace QrMost.Core;

public sealed partial class BridgeConnection : IAsyncDisposable
{
    private sealed class Job(Transfer transfer)
    {
        public Transfer Item { get; set; } = transfer;
        public Func<CancellationToken, Task<Stream>>? Open { get; init; }
        public TransferFile? File { get; set; }
        public CancellationTokenSource Stop { get; } = new();
        public long LastProgress { get; set; }
    }

    private readonly TcpClient client;
    private readonly SslStream stream;
    private readonly string folder;
    // Через один шлюз проходят изменения состояния и запись пакетов.
    private readonly SemaphoreSlim gate = new(1);
    private readonly CancellationTokenSource stop = new();
    private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Job? sending;
    private Job? receiving;
    private int started;

    internal BridgeConnection(TcpClient client, SslStream stream, string peerName, string folder, DeviceKind peerDevice,
        bool supportsText, bool supportsDrawing, bool supportsDrawingZoom, bool supportsDrawingPalette, bool isHost)
    {
        this.client = client;
        this.stream = stream;
        this.folder = folder;
        PeerName = peerName;
        PeerDevice = Enum.IsDefined(peerDevice) ? peerDevice : DeviceKind.Unknown;
        SupportsText = supportsText;
        SupportsDrawing = supportsDrawing;
        SupportsDrawingZoom = supportsDrawing && supportsDrawingZoom;
        SupportsDrawingPalette = supportsDrawing && supportsDrawingPalette;
        this.isHost = isHost;
    }

    public string PeerName { get; }
    public DeviceKind PeerDevice { get; }
    public bool SupportsText { get; }
    public bool SupportsDrawing { get; }
    public bool SupportsDrawingZoom { get; }
    public bool SupportsDrawingPalette { get; }
    public Task Closed => closed.Task;
    // Обработчик события может передать данные интерфейсу или поставить их в очередь.
    public event EventHandler<TransferEventArgs>? TransferChanged;

    public void Start()
    {
        if (Interlocked.Exchange(ref started, 1) == 0)
            _ = ReadLoopAsync();
    }

    public Task<Guid> SendFileAsync(string name, long size, Func<CancellationToken, Task<Stream>> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (!TransferFile.IsName(name) || size < 0)
            throw new ArgumentException("Проверьте имя и размер файла.");

        return OfferAsync(TransferKind.File, name, size, open);
    }

    public Task<Guid> SendLinkAsync(string link)
    {
        link = link.Trim();
        if (!TransferFile.IsLink(link))
            throw new ArgumentException("Введите полный адрес, начинающийся с https:// или http://.");

        return OfferAsync(TransferKind.Link, link, 0, null);
    }

    public const int MaxTextLength = 2000;

    public Task<Guid> SendTextAsync(string text)
    {
        if (!SupportsText)
            throw new InvalidOperationException("Обновите QR-мост на втором устройстве.");
        if (!TransferFile.IsText(text))
            throw new ArgumentException($"Введите текст длиной до {MaxTextLength} символов.");

        return OfferAsync(TransferKind.Text, text, 0, null);
    }

    private async Task<Guid> OfferAsync(TransferKind kind, string name, long size,
        Func<CancellationToken, Task<Stream>>? open)
    {
        await gate.WaitAsync(stop.Token);
        try
        {
            if (sending is not null)
                throw new InvalidOperationException("Сначала завершите текущую отправку.");

            var item = new Transfer(Guid.NewGuid(), kind, name, size, false, DateTimeOffset.UtcNow);
            sending = new Job(item) { Open = open };
            Notify(item);
            await WriteAsync(FrameType.Offer, new Message(item.Id, kind, name, size));
            return item.Id;
        }
        finally { gate.Release(); }
    }

    public Task AcceptAsync(Guid id) => AcceptAsync(id, folder);

    public async Task AcceptAsync(Guid id, string destinationFolder)
    {
        await gate.WaitAsync(stop.Token);
        try
        {
            if (receiving is not { } job || job.Item.Id != id || job.Item.Status != TransferStatus.Waiting)
                return;

            if (job.Item.Kind == TransferKind.File)
            {
                try { job.File = new TransferFile(destinationFolder); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    End(job, TransferStatus.Failed, "Не удалось создать файл в папке загрузок.");
                    await WriteAsync(FrameType.Fail, new Message(id));
                    return;
                }
            }

            SetStatus(job, TransferStatus.Sending);
            await WriteAsync(FrameType.Accept, new Message(id));
        }
        finally { gate.Release(); }
    }

    public async Task DeclineAsync(Guid id)
    {
        await gate.WaitAsync(stop.Token);
        try
        {
            if (receiving is not { } job || job.Item.Id != id || job.Item.Status != TransferStatus.Waiting)
                return;

            End(job, TransferStatus.Declined);
            await WriteAsync(FrameType.Decline, new Message(id));
        }
        finally { gate.Release(); }
    }

    public async Task CancelAsync(Guid id)
    {
        await gate.WaitAsync(stop.Token);
        try
        {
            if (receiving is { } incoming && incoming.Item.Id == id)
            {
                End(incoming, TransferStatus.Cancelled);
                await WriteAsync(FrameType.Cancel, new Message(id));
            }
            else if (sending is { } outgoing && outgoing.Item.Id == id && outgoing.Item.Status != TransferStatus.Cancelling)
            {
                outgoing.Stop.Cancel();
                SetStatus(outgoing, TransferStatus.Cancelling);
                await WriteAsync(FrameType.Cancel, new Message(id));
            }
        }
        finally { gate.Release(); }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var (type, data) = await Wire.ReadAsync(stream, stop.Token);
                await gate.WaitAsync(stop.Token);
                try { await ReadFrameAsync(type, data); }
                finally { gate.Release(); }
            }
        }
        catch (Exception error) when (error is IOException or SocketException or InvalidDataException
            or System.Text.Json.JsonException or OperationCanceledException or ObjectDisposedException)
        {
            // При закрытии соединения отмечаем обе незавершённые передачи.
        }
        finally
        {
            Stop();
            await gate.WaitAsync();
            try
            {
                if (sending is { } outgoing)
                    End(outgoing, TransferStatus.Interrupted);
                if (receiving is { } incoming)
                    End(incoming, TransferStatus.Interrupted);
            }
            finally
            {
                gate.Release();
                try { stream.Dispose(); }
                finally { closed.TrySetResult(); }
            }
        }
    }

    private async Task ReadFrameAsync(FrameType type, byte[] data)
    {
        if (type == FrameType.Data)
        {
            await ReceiveDataAsync(data);
            return;
        }

        if (type is FrameType.Drawing or FrameType.DrawingInk)
        {
            await ReceiveDrawingAsync(type, data);
            return;
        }

        Message message = Wire.ReadMessage(data);
        Guid id = message.Id;
        if (id == Guid.Empty || type is FrameType.Hello or FrameType.Ready)
            throw new InvalidDataException("Пакет не относится к передаче.");

        Job? outgoing = sending?.Item.Id == id ? sending : null;
        Job? incoming = receiving?.Item.Id == id ? receiving : null;
        switch (type)
        {
            case FrameType.Offer:
                await ReceiveOfferAsync(message);
                break;
            case FrameType.Accept when outgoing?.Item.Status == TransferStatus.Waiting:
                SetStatus(outgoing, TransferStatus.Sending);
                _ = Task.Run(() => SendDataAsync(outgoing));
                break;
            case FrameType.Decline when outgoing is not null:
                End(outgoing, TransferStatus.Declined);
                break;
            case FrameType.Finish when incoming?.Item.Status == TransferStatus.Sending:
                await SaveAsync(incoming);
                break;
            case FrameType.Saved when outgoing?.Item.Status is TransferStatus.Sending or TransferStatus.Cancelling:
                End(outgoing, TransferStatus.Completed);
                break;
            case FrameType.Cancel when incoming is not null:
                End(incoming, TransferStatus.Cancelled);
                await WriteAsync(FrameType.Cancelled, new Message(id));
                break;
            case FrameType.Cancel when outgoing is not null:
            case FrameType.Cancelled when outgoing?.Item.Status == TransferStatus.Cancelling:
                End(outgoing!, TransferStatus.Cancelled);
                break;
            case FrameType.Fail when outgoing is not null:
                End(outgoing, TransferStatus.Failed, "Не удалось сохранить данные на другом устройстве.");
                break;
            case FrameType.Fail when incoming is not null:
                End(incoming, TransferStatus.Failed, "Не удалось прочитать данные на другом устройстве.");
                break;
        }
    }

    private async Task ReceiveOfferAsync(Message message)
    {
        bool valid = message.Size >= 0 && message.Kind switch
        {
            TransferKind.File => TransferFile.IsName(message.Name),
            TransferKind.Link => message.Size == 0 && TransferFile.IsLink(message.Name),
            TransferKind.Text => SupportsText && message.Size == 0 && TransferFile.IsText(message.Name),
            _ => false
        };

        if (!valid || receiving is not null || message.Id == sending?.Item.Id)
        {
            await WriteAsync(FrameType.Fail, new Message(message.Id));
            return;
        }

        var item = new Transfer(message.Id, message.Kind, message.Name!, message.Size, true, DateTimeOffset.UtcNow);
        receiving = new Job(item);
        Notify(item);
    }

    private async Task ReceiveDataAsync(byte[] data)
    {
        if (receiving is not { File: { } file } job || job.Item.Status != TransferStatus.Sending)
            return;

        if (data.Length > job.Item.Size - job.Item.Bytes)
        {
            End(job, TransferStatus.Failed, "Получено больше данных, чем указано в предложении.");
            await WriteAsync(FrameType.Fail, new Message(job.Item.Id));
            return;
        }

        try
        {
            await file.Stream.WriteAsync(data, stop.Token);
            Progress(job, data.Length);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            End(job, TransferStatus.Failed, "Не удалось записать файл.");
            await WriteAsync(FrameType.Fail, new Message(job.Item.Id));
        }
    }

    private async Task SaveAsync(Job job)
    {
        try
        {
            if (job.Item.Bytes != job.Item.Size)
                throw new IOException("Размер полученного файла отличается от ожидаемого.");

            string? path = job.File?.Finish(job.Item.Name);
            job.Item = job.Item with { SavedPath = path };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            End(job, TransferStatus.Failed, "Не удалось завершить сохранение файла.");
            await WriteAsync(FrameType.Fail, new Message(job.Item.Id));
            return;
        }

        End(job, TransferStatus.Completed);
        await WriteAsync(FrameType.Saved, new Message(job.Item.Id));
    }

    private async Task SendDataAsync(Job job)
    {
        try
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, job.Stop.Token);
            if (job.Open is { } open)
            {
                await using Stream input = await open(cancel.Token);
                byte[] buffer = new byte[Wire.BlockSize];
                long left = job.Item.Size;
                int count;
                while ((count = await input.ReadAsync(buffer, cancel.Token)) > 0)
                {
                    if (count > left)
                        throw new IOException("Размер файла изменился.");

                    await gate.WaitAsync(cancel.Token);
                    try
                    {
                        if (sending != job || job.Item.Status != TransferStatus.Sending)
                            return;
                        await WriteAsync(FrameType.Data, buffer.AsMemory(0, count));
                        Progress(job, count);
                    }
                    finally { gate.Release(); }
                    left -= count;
                }
                if (left != 0)
                    throw new IOException("Файл прочитан не полностью.");
            }

            await gate.WaitAsync(cancel.Token);
            try
            {
                if (sending == job && job.Item.Status == TransferStatus.Sending)
                    await WriteAsync(FrameType.Finish, new Message(job.Item.Id));
            }
            finally { gate.Release(); }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested || job.Stop.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or SocketException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            await gate.WaitAsync();
            try
            {
                if (!stop.IsCancellationRequested && sending == job && job.Item.Status == TransferStatus.Sending)
                {
                    End(job, TransferStatus.Failed, "Не удалось прочитать файл.");
                    try { await WriteAsync(FrameType.Fail, new Message(job.Item.Id)); }
                    catch (Exception writeError) when (writeError is IOException or SocketException
                        or OperationCanceledException or ObjectDisposedException) { }
                }
            }
            finally { gate.Release(); }
        }
    }

    private void Progress(Job job, int count)
    {
        job.Item = job.Item with { Bytes = job.Item.Bytes + count };
        long now = Environment.TickCount64;
        if (now - job.LastProgress >= 100 || job.Item.Bytes == job.Item.Size)
        {
            job.LastProgress = now;
            Notify(job.Item);
        }
    }

    private void End(Job job, TransferStatus status, string? error = null)
    {
        job.Stop.Cancel();
        job.File?.Dispose();
        if (job.Item.Incoming)
            receiving = null;
        else
            sending = null;

        SetStatus(job, status, error);
    }

    private void SetStatus(Job job, TransferStatus status, string? error = null)
    {
        job.Item = job.Item with { Status = status, Error = error };
        Notify(job.Item);
    }

    private void Notify(Transfer item) => TransferChanged?.Invoke(this, new TransferEventArgs(item));

    private async Task WriteAsync(FrameType type, Message message)
    {
        try { await Wire.WriteAsync(stream, type, message, stop.Token); }
        catch { Stop(); throw; }
    }

    private async Task WriteAsync(FrameType type, ReadOnlyMemory<byte> data)
    {
        try { await Wire.WriteAsync(stream, type, data, stop.Token); }
        catch { Stop(); throw; }
    }

    private void Stop()
    {
        stop.Cancel();
        client.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Stop();
        Start();
        await Closed;
    }
}

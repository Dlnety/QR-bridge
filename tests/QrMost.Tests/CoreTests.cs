using System.Net;
using System.Threading.Channels;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using QrMost.Core;

namespace QrMost.Tests;

[TestClass]
public sealed class CoreTests
{
    [TestMethod]
    [DataRow("https://example.com/pay")]
    [DataRow("bank://pay?id=123")]
    [DataRow("QRMOST1|8.8.8.8|4567|00112233445566778899AABBCCDDEEFF|0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [DataRow("QRMOST1|192.168.1.25|1234|wrong|wrong")]
    public void ForeignQrIsRejected(string text) => Assert.IsFalse(Invitation.TryRead(text, out _));

    [TestMethod]
    public async Task WrongTokenDoesNotConsumeInvitation()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var host = new PairingHost(IPAddress.Loopback);
        string folder = Path.GetTempPath();
        Task<BridgeConnection> waiting = host.WaitAsync("Получатель", folder, timeout.Token, DeviceKind.Laptop);
        string text = (host.Invitation with { Token = new string('0', 32) }).Text;
        await Assert.ThrowsAsync<IOException>(() => PairingClient.ConnectAsync(text, "Ошибка", folder, timeout.Token));
        Assert.IsFalse(waiting.IsCompleted);
        await using var one = await PairingClient.ConnectAsync(host.Invitation.Text, "Отправитель", folder, timeout.Token, DeviceKind.Phone);
        await using var two = await waiting;
        Assert.AreEqual("Получатель", one.PeerName);
        Assert.AreEqual("Отправитель", two.PeerName);
        Assert.AreEqual(DeviceKind.Laptop, one.PeerDevice);
        Assert.AreEqual(DeviceKind.Phone, two.PeerDevice);
    }

    [TestMethod]
    public async Task WrongFingerprintIsRejected()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var host = new PairingHost(IPAddress.Loopback);
        string folder = Path.GetTempPath();
        Task<BridgeConnection> waiting = host.WaitAsync("A", folder, timeout.Token);
        string text = (host.Invitation with { Fingerprint = new string('0', 64) }).Text;
        await Assert.ThrowsAsync<System.Security.Authentication.AuthenticationException>(
            () => PairingClient.ConnectAsync(text, "Б", folder, timeout.Token));
        Assert.IsFalse(waiting.IsCompleted);
        timeout.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(async () => await waiting);
    }

    [TestMethod]
    public async Task FilesGoBothWaysAndWaitForApproval()
    {
        await using var pair = await Pair.CreateAsync();
        byte[] first = Enumerable.Range(0, 330000).Select(i => (byte)(i % 251)).ToArray();
        byte[] second = "Файл в обратную сторону"u8.ToArray();
        bool opened = false;

        Guid firstId = await pair.One.SendFileAsync("фото.jpg", first.Length, _ =>
        {
            opened = true;
            return Task.FromResult<Stream>(new MemoryStream(first));
        });
        Guid secondId = await pair.Two.SendFileAsync("архив.zip", second.Length,
            _ => Task.FromResult<Stream>(new MemoryStream(second)));

        Transfer firstOffer = await Next(pair.ToTwo, firstId, TransferStatus.Waiting);
        Transfer secondOffer = await Next(pair.ToOne, secondId, TransferStatus.Waiting);
        Assert.AreEqual("фото.jpg", firstOffer.Name);
        Assert.AreEqual("архив.zip", secondOffer.Name);
        Assert.IsFalse(opened);
        Assert.IsFalse(Directory.Exists(pair.TwoFolder));

        await Task.WhenAll(pair.One.AcceptAsync(secondId), pair.Two.AcceptAsync(firstId));
        Transfer savedAtOne = await Next(pair.ToOne, secondId, TransferStatus.Completed);
        Transfer savedAtTwo = await Next(pair.ToTwo, firstId, TransferStatus.Completed);
        CollectionAssert.AreEqual(first, await File.ReadAllBytesAsync(savedAtTwo.SavedPath!));
        CollectionAssert.AreEqual(second, await File.ReadAllBytesAsync(savedAtOne.SavedPath!));
    }

    [TestMethod]
    public async Task AcceptCanUseADifferentFolderInAnOpenConnection()
    {
        await using var pair = await Pair.CreateAsync();
        string destination = Path.Combine(pair.TwoFolder, "new");
        Guid id = await pair.One.SendFileAsync("report.txt", 1,
            _ => Task.FromResult<Stream>(new MemoryStream([42])));
        await Next(pair.ToTwo, id, TransferStatus.Waiting);

        await pair.Two.AcceptAsync(id, destination);
        Transfer saved = await Next(pair.ToTwo, id, TransferStatus.Completed);

        Assert.AreEqual(Path.Combine(destination, "report.txt"), saved.SavedPath);
        Assert.IsFalse(File.Exists(Path.Combine(pair.TwoFolder, "report.txt")));
        CollectionAssert.AreEqual(new byte[] { 42 }, await File.ReadAllBytesAsync(saved.SavedPath!));
    }

    [TestMethod]
    public async Task DeclineKeepsTheSourceClosed()
    {
        await using var pair = await Pair.CreateAsync();
        Guid id = await pair.One.SendFileAsync("no.txt", 1, _ => throw new AssertFailedException("Файл прочитан до согласия."));
        await Next(pair.ToTwo, id, TransferStatus.Waiting);
        await pair.Two.DeclineAsync(id);
        await Next(pair.ToOne, id, TransferStatus.Declined);
        Assert.IsFalse(Directory.Exists(pair.TwoFolder));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CancelCleansPartialFile(bool cancelBySender)
    {
        await using var pair = await Pair.CreateAsync();
        Guid id = await pair.One.SendFileAsync("big.txt", 256000, _ => Task.FromResult<Stream>(new SlowStream()));
        await Next(pair.ToTwo, id, TransferStatus.Waiting);
        await pair.Two.AcceptAsync(id);
        await Next(pair.ToTwo, id, TransferStatus.Sending, 1);

        await (cancelBySender ? pair.One.CancelAsync(id) : pair.Two.CancelAsync(id));
        await Task.WhenAll(Next(pair.ToOne, id, TransferStatus.Cancelled), Next(pair.ToTwo, id, TransferStatus.Cancelled));
        Assert.IsEmpty(Directory.GetFiles(pair.TwoFolder));
    }

    [TestMethod]
    public async Task DisconnectMarksTransferInterruptedAndCleansPartialFile()
    {
        await using var pair = await Pair.CreateAsync();
        Guid id = await pair.One.SendFileAsync("big.txt", 256000, _ => Task.FromResult<Stream>(new SlowStream()));
        await Next(pair.ToTwo, id, TransferStatus.Waiting);
        await pair.Two.AcceptAsync(id);
        await Next(pair.ToTwo, id, TransferStatus.Sending, 1);
        await pair.One.DisposeAsync();
        await Next(pair.ToTwo, id, TransferStatus.Interrupted);
        Assert.IsEmpty(Directory.GetFiles(pair.TwoFolder));
    }

    [TestMethod]
    public async Task LinksAreOfferedAndAccepted()
    {
        await using var pair = await Pair.CreateAsync();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => pair.One.SendLinkAsync("bank://send"));
        Guid id = await pair.One.SendLinkAsync("https://example.com/qr");
        Transfer offer = await Next(pair.ToTwo, id, TransferStatus.Waiting);
        Assert.AreEqual("https://example.com/qr", offer.Name);
        Assert.AreEqual(TransferKind.Link, offer.Kind);
        await pair.Two.AcceptAsync(id);
        await Next(pair.ToTwo, id, TransferStatus.Completed);
        await Next(pair.ToOne, id, TransferStatus.Completed);
    }

    [TestMethod]
    public async Task TextPreservesUnicodeAndNewlinesInBothDirectionsAndHistory()
    {
        await using var pair = await Pair.CreateAsync();
        string first = "  Привет! ☀️\r\nВторая строка.  ";
        string second = new('Я', BridgeConnection.MaxTextLength);
        Guid firstId = await pair.One.SendTextAsync(first);
        Guid secondId = await pair.Two.SendTextAsync(second);
        Transfer firstOffer = await Next(pair.ToTwo, firstId, TransferStatus.Waiting);
        Transfer secondOffer = await Next(pair.ToOne, secondId, TransferStatus.Waiting);
        Assert.AreEqual(TransferKind.Text, firstOffer.Kind);
        Assert.AreEqual(first, firstOffer.Name);
        Assert.AreEqual(second, secondOffer.Name);
        Assert.IsTrue(firstOffer.Incoming);
        Assert.IsFalse(Directory.Exists(pair.TwoFolder));

        await Task.WhenAll(pair.Two.AcceptAsync(firstId), pair.One.AcceptAsync(secondId));
        Transfer saved = await Next(pair.ToTwo, firstId, TransferStatus.Completed);
        Assert.AreEqual(second, (await Next(pair.ToOne, secondId, TransferStatus.Completed)).Name);
        Assert.IsNull(saved.SavedPath);
        Assert.IsFalse(Directory.Exists(pair.TwoFolder));

        using var state = new MemoryStream();
        await StateStore.WriteAsync(state, new AppState(1, new AppSettings("Тест", pair.TwoFolder), [saved]));
        state.Position = 0;
        Assert.AreEqual(first, (await StateStore.ReadAsync(state)).History.Single().Name);
        Assert.ThrowsExactly<ArgumentException>(() => pair.One.SendTextAsync(second + "Я"));
        Assert.ThrowsExactly<ArgumentException>(() => pair.One.SendTextAsync(" \n "));
    }

    [TestMethod]
    public async Task BothDevicesSeeDrawingAndClearInTheSameOrder()
    {
        await using var pair = await Pair.CreateAsync();
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var one = Channel.CreateUnbounded<DrawingEventArgs>();
        var two = Channel.CreateUnbounded<DrawingEventArgs>();
        pair.One.DrawingChanged += (_, args) => one.Writer.TryWrite(args);
        pair.Two.DrawingChanged += (_, args) => two.Writer.TryWrite(args);
        Assert.IsTrue(pair.One.SupportsDrawing && pair.Two.SupportsDrawing);
        var first = new DrawingLine(new DrawingPoint(0, 1), new DrawingPoint(ushort.MaxValue, 2));
        var second = new DrawingLine(new DrawingPoint(30, 40), new DrawingPoint(50, 60));

        await Task.WhenAll(pair.One.SendDrawingAsync([first]), pair.Two.SendDrawingAsync([second]));
        var shared = new List<DrawingLine>();
        for (int i = 0; i < 2; i++)
        {
            DrawingEventArgs left = await one.Reader.ReadAsync(time.Token);
            DrawingEventArgs right = await two.Reader.ReadAsync(time.Token);
            Assert.IsFalse(left.Cleared || right.Cleared);
            Assert.AreEqual(left.Lines.Single(), right.Lines.Single());
            shared.Add(left.Lines.Single());
        }
        CollectionAssert.AreEquivalent(new[] { first, second }, shared);

        await pair.One.ClearDrawingAsync();
        await pair.One.SendDrawingAsync([second]);
        foreach (var screen in new[] { one, two })
        {
            Assert.IsTrue((await screen.Reader.ReadAsync(time.Token)).Cleared);
            Assert.AreEqual(second, (await screen.Reader.ReadAsync(time.Token)).Lines.Single());
        }
    }

    [TestMethod]
    public async Task BothDevicesShareZoomAndPanAndKeepOriginalLines()
    {
        await using var pair = await Pair.CreateAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var one = Channel.CreateUnbounded<DrawingEventArgs>();
        var two = Channel.CreateUnbounded<DrawingEventArgs>();
        pair.One.DrawingChanged += (_, args) => one.Writer.TryWrite(args);
        pair.Two.DrawingChanged += (_, args) => two.Writer.TryWrite(args);
        Assert.IsTrue(pair.One.SupportsDrawingZoom && pair.Two.SupportsDrawingZoom);

        var line = new DrawingLine(new DrawingPoint(500, 300), new DrawingPoint(60_000, 50_000));
        await pair.One.SendDrawingAsync([line]);
        Assert.AreEqual(line, (await one.Reader.ReadAsync(timeout.Token)).Lines.Single());
        Assert.AreEqual(line, (await two.Reader.ReadAsync(timeout.Token)).Lines.Single());

        var zoom = DrawingViewport.Normal.ZoomAt(400, 0.3, 0.7);
        var pan = zoom.MoveBy(-0.25, 0.1);
        await pair.One.SetDrawingViewportAsync(zoom);
        await CheckViewport(zoom);
        await pair.Two.SetDrawingViewportAsync(pan);
        await CheckViewport(pan);
        await pair.One.SetDrawingViewportAsync(DrawingViewport.Normal);
        await CheckViewport(DrawingViewport.Normal);
        await pair.Two.SendDrawingAsync([line]);
        Assert.AreEqual(line, (await one.Reader.ReadAsync(timeout.Token)).Lines.Single());
        Assert.AreEqual(line, (await two.Reader.ReadAsync(timeout.Token)).Lines.Single());

        async Task CheckViewport(DrawingViewport expected)
        {
            foreach (var screen in new[] { one, two })
            {
                DrawingEventArgs update = await screen.Reader.ReadAsync(timeout.Token);
                Assert.AreEqual(expected, update.Viewport);
                Assert.IsEmpty(update.Lines);
                Assert.IsFalse(update.Cleared);
            }
        }
    }

    [TestMethod]
    public void ZoomKeepsThePointUnderTheCursorAndPanStopsAtTheEdges()
    {
        var zoom = DrawingViewport.Normal.ZoomAt(400, 0.25, 0.75);
        Assert.AreEqual(0.25, zoom.X + (0.25 - 0.5) / zoom.Scale, 0.00001);
        Assert.AreEqual(0.75, zoom.Y + (0.75 - 0.5) / zoom.Scale, 0.00001);
        var edge = zoom.MoveBy(1000, -1000);
        Assert.AreEqual(0.125, edge.X, 0.00001);
        Assert.AreEqual(0.875, edge.Y, 0.00001);
        Assert.AreEqual(DrawingViewport.Normal, edge.ZoomAt(100));
    }

    [TestMethod]
    public async Task BothDevicesKeepTheBrushOfEveryLine()
    {
        await using var pair = await Pair.CreateAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var one = Channel.CreateUnbounded<DrawingEventArgs>();
        var two = Channel.CreateUnbounded<DrawingEventArgs>();
        pair.One.DrawingChanged += (_, args) => one.Writer.TryWrite(args);
        pair.Two.DrawingChanged += (_, args) => two.Writer.TryWrite(args);
        Assert.IsTrue(pair.One.SupportsDrawingPalette && pair.Two.SupportsDrawingPalette);

        var point = new DrawingPoint(15, 20);
        var end = new DrawingPoint(500, 30_000);
        DrawingLine[] batch = Enumerable.Range(0, BridgeConnection.MaxDrawingLines)
            .Select(index => new DrawingLine(point, end,
                new StrokeStyle((DrawingColor)(index % 6), (DrawingWidth)(index % 3))))
            .ToArray();
        DrawingLine[] dots =
        [
            new DrawingLine(point, point, new StrokeStyle(DrawingColor.Purple, DrawingWidth.Thick)),
            new DrawingLine(end, end, new StrokeStyle(DrawingColor.Blue, DrawingWidth.Thin))
        ];
        await pair.One.SendDrawingAsync(batch);
        await CheckLines(batch);
        await pair.Two.SendDrawingAsync(dots);
        await CheckLines(dots);

        async Task CheckLines(DrawingLine[] expected)
        {
            foreach (var screen in new[] { one, two })
                CollectionAssert.AreEqual(expected, (await screen.Reader.ReadAsync(timeout.Token)).Lines.ToArray());
        }
    }

    [TestMethod]
    public async Task DuplicateNameKeepsExistingFile()
    {
        await using var pair = await Pair.CreateAsync();
        Directory.CreateDirectory(pair.TwoFolder);
        string existing = Path.Combine(pair.TwoFolder, "report.txt");
        await File.WriteAllTextAsync(existing, "первый");
        Guid id = await pair.One.SendFileAsync("report.txt", 0, _ => Task.FromResult<Stream>(new MemoryStream()));
        await Next(pair.ToTwo, id, TransferStatus.Waiting);
        await pair.Two.AcceptAsync(id);
        Transfer item = await Next(pair.ToTwo, id, TransferStatus.Completed);
        Assert.AreEqual("report (1).txt", Path.GetFileName(item.SavedPath));
        Assert.AreEqual("первый", await File.ReadAllTextAsync(existing));
    }

    [TestMethod]
    public async Task SavedStateRestoresHistoryAndMarksPendingAsInterrupted()
    {
        using var file = new MemoryStream();
        var item = new Transfer(Guid.NewGuid(), TransferKind.File, "file.txt", 123, true,
            DateTimeOffset.UtcNow, TransferStatus.Sending, 40, Path.GetTempPath());
        var settings = new AppSettings("Ноутбук", Path.GetTempPath());
        await StateStore.WriteAsync(file, new AppState(1, settings, [item]));
        file.Position = 0;
        AppState loaded = await StateStore.ReadAsync(file, imported: true);
        Assert.AreEqual(settings, loaded.Settings);
        Assert.AreEqual(TransferStatus.Interrupted, loaded.History.Single().Status);
        Assert.IsNull(loaded.History.Single().SavedPath);
    }

    [TestMethod]
    public async Task LegacySettingsWithThemeStillLoad()
    {
        const string oldState = """
            {"Version":1,"Settings":{"DeviceName":"Телефон","Folder":"","Theme":2},"History":[]}
            """;
        using var file = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(oldState));
        AppState state = await StateStore.ReadAsync(file, imported: true, fallbackFolder: Path.GetTempPath());
        Assert.AreEqual("Телефон", state.Settings.DeviceName);
        Assert.AreEqual(Path.GetTempPath(), state.Settings.Folder);
    }

    private static async Task<Transfer> Next(Channel<Transfer> channel, Guid id, TransferStatus status, long min = 0)
    {
        using var time = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            Transfer item = await channel.Reader.ReadAsync(time.Token);
            if (item.Id == id && item.Status == status && item.Bytes >= min)
                return item;
        }
    }

    private sealed class Pair : IAsyncDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "qr-most-test-" + Guid.NewGuid().ToString("N"));
        public BridgeConnection One { get; private set; } = null!;
        public BridgeConnection Two { get; private set; } = null!;
        public Channel<Transfer> ToOne { get; } = Channel.CreateUnbounded<Transfer>();
        public Channel<Transfer> ToTwo { get; } = Channel.CreateUnbounded<Transfer>();
        public string TwoFolder => Path.Combine(root, "two");

        public static async Task<Pair> CreateAsync()
        {
            var pair = new Pair();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var host = new PairingHost(IPAddress.Loopback);
            var setup = host.WaitAsync("Два", pair.TwoFolder, timeout.Token);
            pair.One = await PairingClient.ConnectAsync(host.Invitation.Text, "Один", Path.Combine(pair.root, "one"), timeout.Token);
            pair.Two = await setup;
            pair.One.TransferChanged += (_, item) => pair.ToOne.Writer.TryWrite(item.Transfer);
            pair.Two.TransferChanged += (_, item) => pair.ToTwo.Writer.TryWrite(item.Transfer);
            pair.One.Start();
            pair.Two.Start();
            return pair;
        }

        public async ValueTask DisposeAsync()
        {
            await One.DisposeAsync();
            await Two.DisposeAsync();
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private sealed class SlowStream() : MemoryStream(new byte[64 * 1024])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            if (Position < Length)
                return await base.ReadAsync(buffer, token);
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }
}

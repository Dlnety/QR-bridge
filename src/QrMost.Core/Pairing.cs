using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace QrMost.Core;

public sealed class PairingHost : IDisposable
{
    private readonly TcpListener listener;
    private readonly X509Certificate2 certificate;
    private int started;

    public Invitation Invitation { get; }
    public DateTimeOffset ExpiresAt { get; } = DateTimeOffset.UtcNow.AddMinutes(3);

    public PairingHost(IPAddress address)
    {
        if (!Invitation.IsLocal(address))
            throw new ArgumentException("Выберите локальный IPv4-адрес.", nameof(address));

        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=QR-Most", key, HashAlgorithmName.SHA256);
        var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        // SChannel на Windows использует ключ из системного контейнера.
        certificate = OperatingSystem.IsWindows()
            ? X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null,
                X509KeyStorageFlags.UserKeySet)
            : created;
        if (!ReferenceEquals(created, certificate))
            created.Dispose();
        listener = new TcpListener(address, 0);
        try
        {
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Invitation = new Invitation(address, port, Invitation.MakeToken(),
                certificate.GetCertHashString(HashAlgorithmName.SHA256));
        }
        catch
        {
            listener.Stop();
            certificate.Dispose();
            throw;
        }
    }

    public async Task<BridgeConnection> WaitAsync(string name, string folder, CancellationToken stop = default,
        DeviceKind device = DeviceKind.Unknown, bool drawing = true)
    {
        if (Interlocked.Exchange(ref started, 1) != 0)
            throw new InvalidOperationException("Для нового подключения создайте новый QR-код.");

        using var expiry = CancellationTokenSource.CreateLinkedTokenSource(stop);
        TimeSpan timeLeft = ExpiresAt - DateTimeOffset.UtcNow;
        expiry.CancelAfter(timeLeft > TimeSpan.Zero ? timeLeft : TimeSpan.Zero);

        try
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync(expiry.Token);
                SslStream? ssl = null;
                bool connected = false;
                try
                {
                    if (client.Client.RemoteEndPoint is not IPEndPoint remote || !Invitation.IsLocal(remote.Address))
                        continue;

                    using var attempt = CancellationTokenSource.CreateLinkedTokenSource(expiry.Token);
                    attempt.CancelAfter(TimeSpan.FromSeconds(5));
                    client.NoDelay = true;
                    ssl = new SslStream(client.GetStream());
                    await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = certificate,
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
                    }, attempt.Token);

                    var (type, data) = await Wire.ReadAsync(ssl, attempt.Token);
                    if (type != FrameType.Hello)
                        continue;

                    Message hello = Wire.ReadMessage(data);
                    if (hello.Token is null || !CryptographicOperations.FixedTimeEquals(
                        System.Text.Encoding.ASCII.GetBytes(hello.Token),
                        System.Text.Encoding.ASCII.GetBytes(Invitation.Token)))
                        continue;

                    string peer = PairingClient.CheckName(hello.Name);
                    await Wire.WriteAsync(ssl, FrameType.Ready,
                        new Message(Name: PairingClient.CheckName(name), Device: device, Text: true,
                            Drawing: drawing, DrawingZoom: drawing, DrawingPalette: drawing), attempt.Token);
                    var connection = new BridgeConnection(client, ssl, peer, folder, hello.Device,
                        hello.Text, drawing && hello.Drawing, hello.DrawingZoom, hello.DrawingPalette, isHost: true);
                    connected = true;
                    return connection;
                }
                catch (Exception error) when (error is IOException or SocketException
                    or AuthenticationException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
                {
                    expiry.Token.ThrowIfCancellationRequested();
                }
                finally
                {
                    if (!connected)
                    {
                        client.Dispose();
                        ssl?.Dispose();
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new TimeoutException("Время действия QR-кода истекло. Создайте новый.");
        }
        finally
        {
            listener.Stop();
        }
    }

    public void Dispose()
    {
        listener.Stop();
        certificate.Dispose();
    }
}

public static class PairingClient
{
    public static async Task<BridgeConnection> ConnectAsync(string text, string name, string folder,
        CancellationToken stop = default, DeviceKind device = DeviceKind.Unknown, bool drawing = true)
    {
        if (!Invitation.TryRead(text, out var invite))
            throw new ArgumentException("Это не QR-код QR-моста.", nameof(text));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));

        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        SslStream? ssl = null;
        try
        {
            await client.ConnectAsync(invite.Address, invite.Port, timeout.Token);
            byte[] fingerprint = Convert.FromHexString(invite.Fingerprint);
            ssl = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
                cert is not null && CryptographicOperations.FixedTimeEquals(
                    cert.GetCertHash(HashAlgorithmName.SHA256), fingerprint));
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "QR-Most",
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            }, timeout.Token);

            await Wire.WriteAsync(ssl, FrameType.Hello,
                new Message(Name: CheckName(name), Token: invite.Token, Device: device, Text: true,
                    Drawing: drawing, DrawingZoom: drawing, DrawingPalette: drawing), timeout.Token);
            var (type, data) = await Wire.ReadAsync(ssl, timeout.Token);
            if (type != FrameType.Ready)
                throw new InvalidDataException("Приглашение не принято.");

            Message ready = Wire.ReadMessage(data);
            return new BridgeConnection(client, ssl, CheckName(ready.Name), folder, ready.Device,
                ready.Text, drawing && ready.Drawing, ready.DrawingZoom, ready.DrawingPalette, isHost: false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            client.Dispose();
            ssl?.Dispose();
            throw new TimeoutException("Устройство не ответило. Проверьте сеть и срок действия QR-кода.");
        }
        catch
        {
            client.Dispose();
            ssl?.Dispose();
            throw;
        }
    }

    internal static string CheckName(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 48 || name.Any(char.IsControl))
            throw new InvalidDataException("Имя устройства должно содержать от 1 до 48 знаков.");
        return name;
    }
}

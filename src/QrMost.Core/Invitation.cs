using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace QrMost.Core;

public sealed record Invitation(IPAddress Address, int Port, string Token, string Fingerprint)
{
    private const string Prefix = "QRMOST1";

    // Обычный текст без схемы URL. Его можно скопировать целиком.
    public string Text => $"{Prefix}|{Address}|{Port}|{Token}|{Fingerprint}";

    public static bool TryRead(string? text, out Invitation invitation)
    {
        invitation = null!;
        if (text is null || text.Length > 160)
            return false;

        string[] parts = text.Trim().Split('|');
        if (parts.Length != 5 || parts[0] != Prefix
            || !IPAddress.TryParse(parts[1], out var address) || !IsLocal(address)
            || address.ToString() != parts[1]
            || !int.TryParse(parts[2], out int port) || port is < 1024 or > 65535
            || !IsHex(parts[3], 32) || !IsHex(parts[4], 64))
            return false;

        invitation = new Invitation(address, port, parts[3].ToUpperInvariant(), parts[4].ToUpperInvariant());
        return true;
    }

    private static bool IsHex(string text, int length) =>
        text.Length == length && text.All(Uri.IsHexDigit);

    public static bool IsLocal(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return false;

        byte[] bytes = address.GetAddressBytes();
        return bytes[0] is 10 or 127
            || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 169 && bytes[1] == 254)
            || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    public static IReadOnlyList<IPAddress> FindAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(item => item.OperationalStatus == OperationalStatus.Up)
            .OrderBy(item => item.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
            .ThenByDescending(item => !OperatingSystem.IsAndroid() && item.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(item => item.GetIPProperties().UnicastAddresses.Select(ip => ip.Address))
            .Where(address => IsLocal(address) && !IPAddress.IsLoopback(address))
            .Distinct()
            .ToArray();

    internal static string MakeToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}


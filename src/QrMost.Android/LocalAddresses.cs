using System.Net;
using Android.Content;
using Android.Net;
using QrMost.Core;

namespace QrMost.Mobile.AndroidHost;

internal static class LocalAddresses
{
    public static IReadOnlyList<IPAddress> Find()
    {
        if (global::Android.App.Application.Context.GetSystemService(Context.ConnectivityService)
            is not ConnectivityManager manager)
            return Invitation.FindAddresses();

        var addresses = new List<IPAddress>();
        using var active = manager.ActiveNetwork;
        foreach (var network in manager.GetAllNetworks().OrderByDescending(network => network.Equals(active)))
        {
            using (network)
            {
                using var capabilities = manager.GetNetworkCapabilities(network);
                if (capabilities is null || (!capabilities.HasTransport(TransportType.Wifi)
                    && !capabilities.HasTransport(TransportType.Ethernet))
                    || capabilities.HasTransport(TransportType.Vpn))
                    continue;

                using var properties = manager.GetLinkProperties(network);
                if (properties is null)
                    continue;

                foreach (var link in properties.LinkAddresses)
                {
                    using var ip = link.Address;
                    if (ip?.GetAddress() is not { Length: 4 } bytes)
                        continue;

                    var address = new IPAddress(bytes);
                    if (Invitation.IsLocal(address) && !IPAddress.IsLoopback(address))
                        addresses.Add(address);
                }
            }
        }

        // При раздаче Wi-Fi адрес точки доступа может быть виден только в списке интерфейсов.
        return addresses.Count > 0 ? addresses.Distinct().ToArray() : Invitation.FindAddresses();
    }
}

using System.Net;

namespace HomeDeskGo.Backend.Features.RemoteDesktop;

public sealed record RdpComputer(string Id, string Name, string Host, int Port)
{
    // Tailscale uses the shared IPv4 range and IPv6 unique local addresses.
    private static readonly System.Net.IPNetwork[] PrivateNetworks =
    [
        System.Net.IPNetwork.Parse("10.0.0.0/8"),
        System.Net.IPNetwork.Parse("172.16.0.0/12"),
        System.Net.IPNetwork.Parse("192.168.0.0/16"),
        System.Net.IPNetwork.Parse("100.64.0.0/10"),
        System.Net.IPNetwork.Parse("fc00::/7")
    ];

    public static bool IsPrivateAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return IPAddress.IsLoopback(address) || PrivateNetworks.Any(network => network.Contains(address));
    }
}

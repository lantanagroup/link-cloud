using System.Net;

namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <summary>
/// Recognizes IP addresses that lead into Link's own network rather than out to the internet.
/// </summary>
public static class InternalAddress
{
    private static readonly IPNetwork[] InternalNetworks =
    [
        // "This" network, private, carrier-grade NAT, loopback and link-local (cloud metadata).
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"),
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("198.18.0.0/15"),

        // Azure's platform endpoint: a public address that every virtual machine reaches internally.
        IPNetwork.Parse("168.63.129.16/32"),

        // Multicast, reserved and broadcast.
        IPNetwork.Parse("224.0.0.0/4"),
        IPNetwork.Parse("240.0.0.0/4"),

        // IPv6 unique local, link-local, site-local and multicast.
        IPNetwork.Parse("fc00::/7"),
        IPNetwork.Parse("fe80::/10"),
        IPNetwork.Parse("fec0::/10"),
        IPNetwork.Parse("ff00::/8"),

        // Forms that wrap an IPv4 address, which could be any of the above: compatible (which also
        // covers IPv6 unspecified and loopback), NAT64, Teredo and 6to4.
        IPNetwork.Parse("::/96"),
        IPNetwork.Parse("64:ff9b::/96"),
        IPNetwork.Parse("64:ff9b:1::/48"),
        IPNetwork.Parse("2001::/32"),
        IPNetwork.Parse("2002::/16")
    ];

    /// <summary>
    /// Whether the address is internal. An IPv4 address mapped into IPv6 is judged as IPv4.
    /// </summary>
    public static bool IsInternal(IPAddress address)
    {
        var candidate = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        return InternalNetworks.Any(network => network.Contains(candidate));
    }
}

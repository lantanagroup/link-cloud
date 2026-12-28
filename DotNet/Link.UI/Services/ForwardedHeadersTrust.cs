using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders;

namespace Link.UI.Services;

/// <summary>
/// Which proxies may supply X-Forwarded-* headers, and optionally which X-Forwarded-Host values are allowed.
/// An empty proxy configuration trusts every source so deployments behind an ingress without pinned proxy IPs
/// continue to work, while logging a startup warning. Any configured address or range replaces that.
/// </summary>
public sealed class ForwardedHeadersTrust
{
    public const string ProxiesKey = "ForwardedHeaders:KnownProxies";
    public const string NetworksKey = "ForwardedHeaders:KnownNetworks";
    public const string AllowedHostsKey = "ForwardedHeaders:AllowedHosts";

    public const string TrustAnyWarning =
        "Forwarded headers are accepted from any source. Set ForwardedHeaders:KnownProxies and ForwardedHeaders:KnownNetworks to the ingress addresses.";

    public bool TrustAny { get; private init; }
    public IReadOnlyList<IPAddress> Proxies { get; private init; } = [];
    public IReadOnlyList<IPNetwork> Networks { get; private init; } = [];
    public IReadOnlyList<string> AllowedHosts { get; private init; } = [];

    public static ForwardedHeadersTrust From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var proxies = ReadEntries(configuration, ProxiesKey);
        var networks = ReadEntries(configuration, NetworksKey);
        var allowedHosts = ReadEntries(configuration, AllowedHostsKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (proxies.Count == 0 && networks.Count == 0)
        {
            return new ForwardedHeadersTrust
            {
                TrustAny = true,
                AllowedHosts = allowedHosts
            };
        }

        return new ForwardedHeadersTrust
        {
            TrustAny = false,
            Proxies = proxies.Select(ParseProxy).ToArray(),
            Networks = networks.Select(ParseNetwork).ToArray(),
            AllowedHosts = allowedHosts
        };
    }

    public void Apply(ForwardedHeadersOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
            | ForwardedHeaders.XForwardedProto
            | ForwardedHeaders.XForwardedHost;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();

        if (AllowedHosts.Count > 0)
        {
            options.AllowedHosts.Clear();
            foreach (var host in AllowedHosts)
                options.AllowedHosts.Add(host);
        }

        if (TrustAny)
            return;

        foreach (var proxy in Proxies)
            options.KnownProxies.Add(proxy);
        foreach (var network in Networks)
            options.KnownIPNetworks.Add(network);
    }

    private static IPAddress ParseProxy(string entry)
    {
        if (IPAddress.TryParse(entry, out var address))
            return address;

        throw new InvalidOperationException($"{ProxiesKey} contains \"{entry}\", which is not an IP address.");
    }

    private static IPNetwork ParseNetwork(string entry)
    {
        if (IPNetwork.TryParse(entry, out var network))
            return network;

        throw new InvalidOperationException($"{NetworksKey} contains \"{entry}\", which is not a CIDR range.");
    }

    private static List<string> ReadEntries(IConfiguration configuration, string key)
    {
        var section = configuration.GetSection(key);
        if (!section.Exists())
            return [];

        var children = section.GetChildren().ToList();
        if (children.Count == 0)
        {
            var single = section.Value?.Trim();
            if (string.IsNullOrEmpty(single))
                return [];

            return [single];
        }

        var values = new List<string>(children.Count);
        foreach (var child in children)
        {
            var text = child.Value?.Trim();
            if (string.IsNullOrEmpty(text))
                throw new InvalidOperationException($"{key} contains an empty entry.");

            values.Add(text);
        }

        return values;
    }
}
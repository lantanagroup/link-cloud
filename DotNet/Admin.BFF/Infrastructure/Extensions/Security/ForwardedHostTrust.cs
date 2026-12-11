using System.Net;
using Microsoft.AspNetCore.Builder;
using ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders;

namespace LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.Security
{
    /// <summary>
    /// Decides which forwarded headers Admin.BFF applies.
    /// X-Forwarded-For and X-Forwarded-Proto are always applied, as before.
    /// X-Forwarded-Host is applied only when ForwardedHeaders:AllowedHosts lists at least one host,
    /// and then only for a listed host. Link.UI proxies sign-in to Admin.BFF from its own host, and the
    /// sign-in redirect URI and callback must use that host, not Admin.BFF's internal address.
    /// The proxy that sent the headers has to be trusted as well. AllowedHosts does not do that.
    /// ForwardedHeaders:KnownProxies and ForwardedHeaders:KnownNetworks name the proxy, the same keys
    /// Link.UI uses. When neither is set, the framework default stands and only a loopback peer is trusted,
    /// so a mesh sidecar or another container is ignored. A configured list replaces that default.
    /// See dev-docs/link-ui-sign-in.md.
    /// </summary>
    public sealed class ForwardedHostTrust
    {
        public const string AllowedHostsKey = "ForwardedHeaders:AllowedHosts";
        public const string ProxiesKey = "ForwardedHeaders:KnownProxies";
        public const string NetworksKey = "ForwardedHeaders:KnownNetworks";

        private ForwardedHostTrust(
            IReadOnlyList<string> allowedHosts,
            IReadOnlyList<IPAddress> proxies,
            IReadOnlyList<IPNetwork> networks)
        {
            AllowedHosts = allowedHosts;
            Proxies = proxies;
            Networks = networks;
        }

        public IReadOnlyList<string> AllowedHosts { get; }
        public IReadOnlyList<IPAddress> Proxies { get; }
        public IReadOnlyList<IPNetwork> Networks { get; }

        /// <summary>
        /// True when a configured proxy list replaces the framework default.
        /// </summary>
        public bool RestrictsProxies => Proxies.Count > 0 || Networks.Count > 0;

        public static string[] ReadAllowedHosts(IConfiguration configuration) =>
            (configuration.GetSection(AllowedHostsKey).Get<string[]>() ?? [])
                .Select(host => host?.Trim() ?? string.Empty)
                .Where(host => host.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        public static ForwardedHostTrust From(IConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            return new ForwardedHostTrust(
                ReadAllowedHosts(configuration),
                ReadEntries(configuration, ProxiesKey).Select(ParseProxy).ToArray(),
                ReadEntries(configuration, NetworksKey).Select(ParseNetwork).ToArray());
        }

        public void Apply(ForwardedHeadersOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            if (AllowedHosts.Count > 0)
            {
                options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;
                options.AllowedHosts.Clear();
                foreach (var host in AllowedHosts)
                    options.AllowedHosts.Add(host);
            }

            if (!RestrictsProxies)
                return;

            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();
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
}

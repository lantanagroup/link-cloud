using Microsoft.AspNetCore.HttpOverrides;

namespace LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.Security
{
    /// <summary>
    /// Decides which forwarded headers Admin.BFF applies.
    /// X-Forwarded-For and X-Forwarded-Proto are always applied, as before.
    /// X-Forwarded-Host is applied only when ForwardedHeaders:AllowedHosts lists at least one host,
    /// and then only for a listed host. Link.UI proxies sign-in to Admin.BFF from its own host, and the
    /// sign-in redirect URI and callback must use that host, not Admin.BFF's internal address.
    /// See dev-docs/link-ui-sign-in.md.
    /// </summary>
    public static class ForwardedHostTrust
    {
        public const string AllowedHostsKey = "ForwardedHeaders:AllowedHosts";

        public static string[] AllowedHosts(IConfiguration configuration) =>
            (configuration.GetSection(AllowedHostsKey).Get<string[]>() ?? [])
                .Select(host => host?.Trim() ?? string.Empty)
                .Where(host => host.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        public static void Apply(ForwardedHeadersOptions options, IReadOnlyList<string> allowedHosts)
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            if (allowedHosts.Count == 0)
                return;

            options.ForwardedHeaders |= ForwardedHeaders.XForwardedHost;
            options.AllowedHosts.Clear();
            foreach (var host in allowedHosts)
                options.AllowedHosts.Add(host);
        }
    }
}

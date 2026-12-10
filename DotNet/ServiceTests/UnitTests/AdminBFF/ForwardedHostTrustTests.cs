using FluentAssertions;
using LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Net;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.AdminBFF;

/// <summary>
/// Link.UI proxies sign-in to Admin.BFF from its own host. Admin.BFF builds the OpenID Connect
/// redirect URI from the request host, so it must take that host from X-Forwarded-Host, and only
/// for hosts it is configured to serve.
/// </summary>
[Trait("Category", "UnitTests")]
public class ForwardedHostTrustTests
{
    [Fact]
    public void Allowed_hosts_are_read_trimmed_and_without_blanks_or_duplicates()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:AllowedHosts:0"] = " dev-link-ui.nhsnlink.org ",
                ["ForwardedHeaders:AllowedHosts:1"] = "",
                ["ForwardedHeaders:AllowedHosts:2"] = "DEV-LINK-UI.nhsnlink.org",
                ["ForwardedHeaders:AllowedHosts:3"] = "dev-admin.nhsnlink.org"
            })
            .Build();

        ForwardedHostTrust.AllowedHosts(configuration)
            .Should().Equal("dev-link-ui.nhsnlink.org", "dev-admin.nhsnlink.org");
    }

    [Fact]
    public void No_allowed_hosts_means_no_allowed_hosts()
    {
        ForwardedHostTrust.AllowedHosts(new ConfigurationBuilder().Build()).Should().BeEmpty();
    }

    [Fact]
    public async Task Without_allowed_hosts_the_forwarded_host_is_ignored_as_before()
    {
        var context = await Run([], forwardedHost: "dev-link-ui.nhsnlink.org");

        context.Request.Host.Value.Should().Be("bff-svc");
        context.Request.Scheme.Should().Be("https");
    }

    [Fact]
    public async Task A_listed_forwarded_host_becomes_the_request_host()
    {
        var context = await Run(["dev-link-ui.nhsnlink.org"], forwardedHost: "dev-link-ui.nhsnlink.org");

        context.Request.Host.Value.Should().Be("dev-link-ui.nhsnlink.org");
        context.Request.Scheme.Should().Be("https");
    }

    [Fact]
    public async Task An_unlisted_forwarded_host_is_rejected()
    {
        var context = await Run(["dev-link-ui.nhsnlink.org"], forwardedHost: "evil.example");

        context.Request.Host.Value.Should().Be("bff-svc");
    }

    private static async Task<HttpContext> Run(string[] allowedHosts, string forwardedHost)
    {
        var options = new ForwardedHeadersOptions();
        ForwardedHostTrust.Apply(options, allowedHosts);

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Loopback;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("bff-svc");
        context.Request.Headers["X-Forwarded-For"] = "10.0.0.5";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = forwardedHost;

        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, Options.Create(options));
        await middleware.Invoke(context);
        return context;
    }
}

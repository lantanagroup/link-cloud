using FluentAssertions;
using LantanaGroup.Link.LinkAdmin.BFF.Infrastructure.Extensions.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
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

        ForwardedHostTrust.ReadAllowedHosts(configuration)
            .Should().Equal("dev-link-ui.nhsnlink.org", "dev-admin.nhsnlink.org");
    }

    [Fact]
    public void No_allowed_hosts_means_no_allowed_hosts()
    {
        ForwardedHostTrust.ReadAllowedHosts(new ConfigurationBuilder().Build()).Should().BeEmpty();
    }

    [Fact]
    public void An_invalid_proxy_names_the_key()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ForwardedHeaders:KnownProxies:0"] = "not-an-ip"
            })
            .Build();

        var act = () => ForwardedHostTrust.From(configuration);

        act.Should().Throw<InvalidOperationException>()
            .Which.Message.Should().Contain("ForwardedHeaders:KnownProxies");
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

    [Fact]
    public async Task A_non_loopback_proxy_is_ignored_until_it_is_configured()
    {
        var context = await Run(
            ["dev-link-ui.nhsnlink.org"],
            forwardedHost: "dev-link-ui.nhsnlink.org",
            remote: IPAddress.Parse("192.0.2.1"));

        context.Request.Host.Value.Should().Be("bff-svc");
        context.Request.Scheme.Should().Be("http");
    }

    [Fact]
    public async Task A_configured_non_loopback_proxy_is_honored()
    {
        var context = await Run(
            ["dev-link-ui.nhsnlink.org"],
            "dev-link-ui.nhsnlink.org",
            IPAddress.Parse("192.0.2.1"),
            [("ForwardedHeaders:KnownProxies:0", "192.0.2.1")]);

        context.Request.Host.Value.Should().Be("dev-link-ui.nhsnlink.org");
        context.Request.Scheme.Should().Be("https");
    }

    private static async Task<HttpContext> Run(
        string[] allowedHosts,
        string forwardedHost,
        IPAddress? remote = null,
        IReadOnlyList<(string Key, string Value)>? extra = null)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < allowedHosts.Length; i++)
            values[$"{ForwardedHostTrust.AllowedHostsKey}:{i}"] = allowedHosts[i];
        if (extra is not null)
        {
            foreach (var (key, value) in extra)
                values[key] = value;
        }

        var options = new ForwardedHeadersOptions();
        ForwardedHostTrust.From(new ConfigurationBuilder().AddInMemoryCollection(values).Build()).Apply(options);

        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote ?? IPAddress.Loopback;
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

/// <summary>
/// The warning sits after the real forwarded-headers middleware. A remaining X-Forwarded-Host
/// is the signal that the host was not applied.
/// </summary>
[Trait("Category", "UnitTests")]
public class ForwardedHostNotAppliedTests
{
    private static readonly IPAddress Proxy = IPAddress.Parse("192.0.2.1");
    private const string ListedHost = "dev-link-ui.nhsnlink.org";

    [Fact]
    public async Task An_untrusted_peer_warns_once_and_leaves_the_host()
    {
        var pipeline = Build(["dev-link-ui.nhsnlink.org"]);

        var first = await Send(pipeline, Proxy);
        var second = await Send(pipeline, Proxy);

        first.Request.Host.Value.Should().Be("bff-svc");
        second.Request.Host.Value.Should().Be("bff-svc");
        pipeline.Logger.Warnings.Should().ContainSingle();
        var warning = pipeline.Logger.Warnings[0];
        warning.Should().Contain("192.0.2.1");
        warning.Should().Contain("ForwardedHeaders:AllowedHosts");
        warning.Should().Contain("ForwardedHeaders:KnownProxies");
        warning.Should().Contain("ForwardedHeaders:KnownNetworks");
        warning.Should().NotContain(ListedHost);
    }

    [Fact]
    public async Task A_second_request_inside_the_minute_does_not_warn_again()
    {
        var pipeline = Build(["dev-link-ui.nhsnlink.org"]);

        await Send(pipeline, Proxy);
        pipeline.Clock.Advance(TimeSpan.FromSeconds(59));
        await Send(pipeline, Proxy);

        pipeline.Logger.Warnings.Should().ContainSingle();

        pipeline.Clock.Advance(TimeSpan.FromSeconds(1));
        await Send(pipeline, Proxy);

        pipeline.Logger.Warnings.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_trusted_peer_does_not_warn()
    {
        var pipeline = Build(
            ["dev-link-ui.nhsnlink.org"],
            [("ForwardedHeaders:KnownProxies:0", "192.0.2.1")]);

        var context = await Send(pipeline, Proxy);

        context.Request.Host.Value.Should().Be(ListedHost);
        context.Request.Headers.ContainsKey("X-Forwarded-Host").Should().BeFalse();
        pipeline.Logger.Warnings.Should().BeEmpty();
    }

    [Fact]
    public async Task A_trusted_peer_with_an_unlisted_host_warns_and_leaves_the_host()
    {
        var pipeline = Build(
            ["dev-link-ui.nhsnlink.org"],
            [("ForwardedHeaders:KnownProxies:0", "192.0.2.1")]);

        var context = await Send(pipeline, Proxy, forwardedHost: "evil.example");

        context.Request.Host.Value.Should().Be("bff-svc");
        pipeline.Logger.Warnings.Should().ContainSingle()
            .Which.Should().NotContain("evil.example");
    }

    [Fact]
    public async Task Without_allowed_hosts_there_is_no_warning()
    {
        var pipeline = Build([]);

        var context = await Send(pipeline, Proxy);

        context.Request.Host.Value.Should().Be("bff-svc");
        context.Request.Headers.ContainsKey("X-Forwarded-Host").Should().BeTrue();
        pipeline.Logger.Warnings.Should().BeEmpty();
    }

    private static Pipeline Build(
        string[] allowedHosts,
        IReadOnlyList<(string Key, string Value)>? extra = null)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 0; i < allowedHosts.Length; i++)
            values[$"{ForwardedHostTrust.AllowedHostsKey}:{i}"] = allowedHosts[i];
        if (extra is not null)
        {
            foreach (var (key, value) in extra)
                values[key] = value;
        }

        var trust = ForwardedHostTrust.From(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        var options = new ForwardedHeadersOptions();
        trust.Apply(options);

        var logger = new ListLogger();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
        var warning = new ForwardedHostNotAppliedMiddleware(_ => Task.CompletedTask, logger, clock, trust);
        var forwarded = new ForwardedHeadersMiddleware(
            context => warning.Invoke(context),
            NullLoggerFactory.Instance,
            Options.Create(options));

        return new Pipeline(forwarded, logger, clock);
    }

    private static async Task<HttpContext> Send(Pipeline pipeline, IPAddress remote, string forwardedHost = ListedHost)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = remote;
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("bff-svc");
        context.Request.Headers["X-Forwarded-For"] = "10.0.0.5";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = forwardedHost;

        await pipeline.Forwarded.Invoke(context);
        return context;
    }

    private sealed class Pipeline(ForwardedHeadersMiddleware forwarded, ListLogger logger, FakeTimeProvider clock)
    {
        public ForwardedHeadersMiddleware Forwarded { get; } = forwarded;
        public ListLogger Logger { get; } = logger;
        public FakeTimeProvider Clock { get; } = clock;
    }

    private sealed class ListLogger : ILogger<ForwardedHostNotAppliedMiddleware>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }
}

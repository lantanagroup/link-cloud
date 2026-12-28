using System.Net;
using FluentAssertions;
using Link.UI.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Link.UI.Tests;

public class ForwardedHeadersTrustTests
{
    [Fact]
    public void Unset_trusts_every_source()
    {
        var trust = ForwardedHeadersTrust.From(Config());

        trust.TrustAny.Should().BeTrue();
        trust.Proxies.Should().BeEmpty();
        trust.Networks.Should().BeEmpty();

        var options = Applied(trust);
        options.KnownProxies.Should().BeEmpty();
        options.KnownIPNetworks.Should().BeEmpty();
        options.ForwardLimit.Should().Be(1);
        options.ForwardedHeaders.Should().Be(
            ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost);
    }

    [Fact]
    public void Proxies_only_replace_the_defaults()
    {
        var trust = ForwardedHeadersTrust.From(Config(("ForwardedHeaders:KnownProxies:0", "192.0.2.1")));

        trust.TrustAny.Should().BeFalse();
        trust.Proxies.Should().ContainSingle().Which.Should().Be(IPAddress.Parse("192.0.2.1"));
        trust.Networks.Should().BeEmpty();

        var options = Applied(trust);
        options.KnownProxies.Should().ContainSingle().Which.Should().Be(IPAddress.Parse("192.0.2.1"));
        options.KnownIPNetworks.Should().BeEmpty();
    }

    [Fact]
    public void Networks_only_replace_the_defaults()
    {
        var trust = ForwardedHeadersTrust.From(Config(("ForwardedHeaders:KnownNetworks:0", "192.0.2.0/24")));

        trust.TrustAny.Should().BeFalse();
        trust.Proxies.Should().BeEmpty();
        trust.Networks.Should().ContainSingle();
        trust.Networks[0].BaseAddress.Should().Be(IPAddress.Parse("192.0.2.0"));

        var options = Applied(trust);
        options.KnownProxies.Should().BeEmpty();
        options.KnownIPNetworks.Should().ContainSingle();
    }

    [Fact]
    public void Proxies_and_networks_are_both_trusted()
    {
        var trust = ForwardedHeadersTrust.From(Config(
            ("ForwardedHeaders:KnownProxies:0", "192.0.2.10"),
            ("ForwardedHeaders:KnownProxies:1", "2001:db8::1"),
            ("ForwardedHeaders:KnownNetworks:0", "10.0.0.0/8")));

        trust.TrustAny.Should().BeFalse();
        trust.Proxies.Should().HaveCount(2);
        trust.Networks.Should().ContainSingle();

        var options = Applied(trust);
        options.KnownProxies.Should().HaveCount(2);
        options.KnownIPNetworks.Should().ContainSingle();
        options.KnownIPNetworks.Single().Contains(IPAddress.Parse("10.1.2.3")).Should().BeTrue();
        options.KnownIPNetworks.Single().Contains(IPAddress.Parse("192.0.2.1")).Should().BeFalse();
    }

    [Fact]
    public void A_single_proxy_value_is_one_entry()
    {
        var trust = ForwardedHeadersTrust.From(Config(("ForwardedHeaders:KnownProxies", "192.0.2.8")));

        trust.TrustAny.Should().BeFalse();
        trust.Proxies.Should().ContainSingle().Which.Should().Be(IPAddress.Parse("192.0.2.8"));
    }

    [Theory]
    [InlineData("ForwardedHeaders:KnownProxies:0", "not-an-ip", "ForwardedHeaders:KnownProxies")]
    [InlineData("ForwardedHeaders:KnownProxies:0", "192.0.2.0/24", "ForwardedHeaders:KnownProxies")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "not-a-range", "ForwardedHeaders:KnownNetworks")]
    [InlineData("ForwardedHeaders:KnownNetworks:0", "", "ForwardedHeaders:KnownNetworks")]
    public void An_invalid_entry_names_the_key(string key, string value, string expectedKey)
    {
        var act = () => ForwardedHeadersTrust.From(Config((key, value)));

        act.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(expectedKey);
    }

    [Fact]
    public void AllowedHosts_restricts_forwarded_host_when_configured()
    {
        var trust = ForwardedHeadersTrust.From(Config(
            ("ForwardedHeaders:AllowedHosts:0", "link-ui.example.org"),
            ("ForwardedHeaders:AllowedHosts:1", "LINK-UI.EXAMPLE.ORG")));

        trust.TrustAny.Should().BeTrue();
        trust.AllowedHosts.Should().ContainSingle().Which.Should().Be("link-ui.example.org");

        var options = Applied(trust);
        options.AllowedHosts.Should().ContainSingle().Which.Should().Be("link-ui.example.org");
    }
    private static ForwardedHeadersOptions Applied(ForwardedHeadersTrust trust)
    {
        var options = new ForwardedHeadersOptions();
        options.KnownProxies.Should().NotBeEmpty();
        trust.Apply(options);
        return options;
    }

    private static IConfiguration Config(params (string Key, string? Value)[] entries)
    {
        var values = entries.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }
}

using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class FhirHostGuardTests
{
    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    public async Task IsBlockedAsync_InternalHost_ReturnsTrue(string host)
    {
        Assert.True(await BuildSut().IsBlockedAsync(host));
    }

    [Fact]
    public async Task IsBlockedAsync_PublicHost_ReturnsFalse()
    {
        Assert.False(await BuildSut().IsBlockedAsync("8.8.8.8"));
    }

    [Fact]
    public async Task IsBlockedAsync_HostDoesNotResolve_ReturnsFalse()
    {
        Assert.False(await BuildSut().IsBlockedAsync("no-such-host.invalid"));
    }

    [Fact]
    public async Task IsBlockedAsync_InternalAddressesAllowed_ReturnsFalse()
    {
        Assert.False(await BuildSut(allowInternalAddresses: true).IsBlockedAsync("localhost"));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    public async Task ConnectAsync_InternalHost_RefusesWithoutConnecting(string host)
    {
        using var listener = StartListener();

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await BuildSut().ConnectAsync(new DnsEndPoint(host, PortOf(listener)), CancellationToken.None));

        Assert.False(listener.Pending());
    }

    [Fact]
    public async Task ConnectAsync_InternalAddressesAllowed_Connects()
    {
        using var listener = StartListener();

        await using var stream = await BuildSut(allowInternalAddresses: true)
            .ConnectAsync(new DnsEndPoint("127.0.0.1", PortOf(listener)), CancellationToken.None);

        Assert.True(stream.CanWrite);
    }

    private static FhirHostGuard BuildSut(bool allowInternalAddresses = false) =>
        new(Options.Create(new FhirServerConnectionSettings { AllowInternalAddresses = allowInternalAddresses }));

    private static TcpListener StartListener()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;
}

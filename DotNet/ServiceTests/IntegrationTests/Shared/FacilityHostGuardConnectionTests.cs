using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Shared;

/// <summary>
/// The guard's connections, against a real local socket.
/// </summary>
[Trait("Category", "IntegrationTests")]
public sealed class FacilityHostGuardConnectionTests : IDisposable
{
    // Reserved, so a real lookup never resolves it.
    private const string UnresolvableHost = "ehr.invalid";

    private static readonly IPAddress PublicAddress = IPAddress.Parse("192.0.2.1");

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public FacilityHostGuardConnectionTests()
    {
        _listener.Start();
    }

    public void Dispose()
    {
        _listener.Dispose();
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    public async Task ConnectAsync_InternalHost_RefusesWithoutConnecting(string host)
    {
        var sut = new FacilityHostGuard(BuildOptions(allowInternalAddresses: false));

        await Assert.ThrowsAsync<InternalAddressException>(() => ConnectAsync(sut, host));

        Assert.False(_listener.Pending());
    }

    [Fact]
    public async Task ConnectAsync_OneOfSeveralAddressesIsInternal_RefusesWithoutConnecting()
    {
        var sut = new FakeLookupGuard(allowInternalAddresses: false, [IPAddress.Loopback, PublicAddress]);

        await Assert.ThrowsAsync<InternalAddressException>(() => ConnectAsync(sut, UnresolvableHost));

        Assert.False(_listener.Pending());
    }

    [Fact]
    public async Task ConnectAsync_AllowedHost_ConnectsToTheAddressesItChecked()
    {
        var sut = new FakeLookupGuard(allowInternalAddresses: true, [IPAddress.Loopback]);

        // Connecting by name would fail: only the fake lookup knows this one.
        await using var stream = await ConnectAsync(sut, UnresolvableHost);

        Assert.True(stream.CanWrite);
        Assert.Equal(1, sut.Lookups);
    }

    [Fact]
    public async Task IsBlockedAsync_NameDoesNotResolve_ReturnsFalse()
    {
        var sut = new FacilityHostGuard(BuildOptions(allowInternalAddresses: false));

        Assert.False(await sut.IsBlockedAsync(UnresolvableHost));
    }

    private async Task<Stream> ConnectAsync(FacilityHostGuard sut, string host)
    {
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        return await sut.ConnectAsync(new DnsEndPoint(host, port), CancellationToken.None);
    }

    private static IOptions<FacilityConnectionSettings> BuildOptions(bool allowInternalAddresses)
    {
        return Options.Create(new FacilityConnectionSettings { AllowInternalAddresses = allowInternalAddresses });
    }

    private sealed class FakeLookupGuard : FacilityHostGuard
    {
        private readonly IPAddress[] _addresses;

        public FakeLookupGuard(bool allowInternalAddresses, IPAddress[] addresses) : base(BuildOptions(allowInternalAddresses))
        {
            _addresses = addresses;
        }

        public int Lookups { get; private set; }

        protected override Task<IPAddress[]> LookUpAsync(string host, CancellationToken cancellationToken)
        {
            Lookups++;
            return Task.FromResult(_addresses);
        }
    }
}

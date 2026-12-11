using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class FacilityHostGuardTests
{
    private const string Host = "ehr.example.org";
    private const string PublicAddress = "8.8.8.8";

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    public async Task IsBlockedAsync_InternalAddress_ReturnsTrue(string address)
    {
        Assert.True(await BuildSut().IsBlockedAsync(address));
    }

    [Fact]
    public async Task IsBlockedAsync_PublicAddress_ReturnsFalse()
    {
        Assert.False(await BuildSut().IsBlockedAsync(PublicAddress));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData(PublicAddress, "10.0.0.1")]
    [InlineData("10.0.0.1", PublicAddress)]
    public async Task IsBlockedAsync_NameWithAnyInternalAddress_ReturnsTrue(params string[] addresses)
    {
        Assert.True(await BuildSut(addresses: addresses).IsBlockedAsync(Host));
    }

    [Fact]
    public async Task IsBlockedAsync_NameDoesNotResolve_ReturnsFalse()
    {
        Assert.False(await BuildSut().IsBlockedAsync(Host));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("::1")]
    public async Task IsBlockedAsync_PrivateAddressWhenAllowed_ReturnsFalse(string address)
    {
        Assert.False(await BuildSut(allowInternalAddresses: true).IsBlockedAsync(address));
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("168.63.129.16")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("fe80::1")]
    public async Task IsBlockedAsync_CloudMetadataWhenInternalAllowed_ReturnsTrue(string address)
    {
        Assert.True(await BuildSut(allowInternalAddresses: true).IsBlockedAsync(address));
    }

    [Fact]
    public async Task ResolveAsync_NameWithOnlyPublicAddresses_ReturnsThem()
    {
        var addresses = await BuildSut(addresses: [PublicAddress, "1.1.1.1"]).ResolveAsync(Host);

        Assert.Equal([IPAddress.Parse(PublicAddress), IPAddress.Parse("1.1.1.1")], addresses);
    }

    [Fact]
    public async Task ResolveAsync_NameWithAnyInternalAddress_Throws()
    {
        await Assert.ThrowsAsync<InternalAddressException>(() =>
            BuildSut(addresses: [PublicAddress, "10.0.0.1"]).ResolveAsync(Host));
    }

    [Fact]
    public async Task ResolveAsync_NameWithNoAddresses_ThrowsHostNotFound()
    {
        var exception = await Assert.ThrowsAsync<SocketException>(() => BuildSut().ResolveAsync(Host));

        Assert.Equal(SocketError.HostNotFound, exception.SocketErrorCode);
    }

    private static FacilityHostGuard BuildSut(bool allowInternalAddresses = false, params string[] addresses)
    {
        var settings = new FacilityConnectionSettings { AllowInternalAddresses = allowInternalAddresses };

        return new FakeLookupGuard(settings, addresses);
    }

    private sealed class FakeLookupGuard : FacilityHostGuard
    {
        private readonly string[] _addresses;

        public FakeLookupGuard(FacilityConnectionSettings settings, string[] addresses) : base(Options.Create(settings))
        {
            _addresses = addresses;
        }

        protected override Task<IPAddress[]> LookUpAsync(string host, CancellationToken cancellationToken)
        {
            return Task.FromResult(_addresses
                .Select(IPAddress.Parse)
                .ToArray());
        }
    }
}

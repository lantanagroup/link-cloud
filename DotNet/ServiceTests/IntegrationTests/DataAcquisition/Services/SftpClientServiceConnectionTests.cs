using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Configuration;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.Sftp;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using System.Net;
using System.Net.Sockets;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Services;

/// <summary>
/// Which addresses the SFTP client connects to, against a local socket that hangs up before the SSH handshake.
/// </summary>
[Trait("Category", "IntegrationTests")]
public sealed class SftpClientServiceConnectionTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public SftpClientServiceConnectionTests()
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
    public async Task OpenSessionAsync_InternalHost_RefusesWithoutConnecting(string host)
    {
        var settings = Options.Create(new FacilityConnectionSettings());

        await Assert.ThrowsAsync<InternalAddressException>(() => OpenSessionAsync(new FacilityHostGuard(settings), host));

        Assert.False(_listener.Pending());
    }

    [Fact]
    public async Task OpenSessionAsync_FirstAddressUnreachable_ConnectsToTheNextOneTheGuardReturned()
    {
        var hostGuard = new Mock<IFacilityHostGuard>();
        hostGuard
            .Setup(g => g.ResolveAsync("sftp.invalid", It.IsAny<CancellationToken>()))
            .ReturnsAsync([IPAddress.Parse("127.0.0.2"), IPAddress.Loopback]);

        var accepting = _listener.AcceptTcpClientAsync();
        var opening = Record.ExceptionAsync(() => OpenSessionAsync(hostGuard.Object, "sftp.invalid"));
        using (await accepting.WaitAsync(TimeSpan.FromSeconds(10)))
        {
        }

        Assert.NotNull(await opening);
    }

    private Task<ISftpSession> OpenSessionAsync(IFacilityHostGuard hostGuard, string host)
    {
        var service = new SftpClientService(NullLogger<SftpClientService>.Instance,
                                            Mock.Of<ISftpCredentialService>(),
                                            hostGuard);

        return service.OpenSessionAsync(host,
                                        ((IPEndPoint)_listener.LocalEndpoint).Port,
                                        new SftpCredentialsModel { Username = "user", Password = "password" },
                                        TimeSpan.FromSeconds(5),
                                        CancellationToken.None);
    }
}

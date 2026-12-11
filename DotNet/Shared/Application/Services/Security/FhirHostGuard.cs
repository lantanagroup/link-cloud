using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;

namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <inheritdoc />
public class FhirHostGuard : IFhirHostGuard
{
    private readonly FhirServerConnectionSettings _settings;

    public FhirHostGuard(IOptions<FhirServerConnectionSettings> settings)
    {
        _settings = settings.Value;
    }

    /// <inheritdoc />
    public async Task<bool> IsBlockedAsync(string host, CancellationToken cancellationToken = default)
    {
        if (_settings.AllowInternalAddresses)
        {
            return false;
        }

        try
        {
            var addresses = await ResolveAsync(host, cancellationToken);
            return addresses.Any(InternalAddress.IsInternal);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken)
    {
        var addresses = await ResolveAsync(endPoint.Host, cancellationToken);

        if (!_settings.AllowInternalAddresses && addresses.Any(InternalAddress.IsInternal))
        {
            throw new HttpRequestException("The FHIR server host resolves to an internal address.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };

        try
        {
            await socket.ConnectAsync(addresses, endPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    // Dns refuses 0.0.0.0 and :: outright, so a literal address never goes through it.
    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        return IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);
    }
}

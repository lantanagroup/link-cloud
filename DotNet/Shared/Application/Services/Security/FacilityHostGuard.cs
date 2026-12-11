using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Sockets;

namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <inheritdoc />
public class FacilityHostGuard : IFacilityHostGuard
{
    private readonly FacilityConnectionSettings _settings;

    public FacilityHostGuard(IOptions<FacilityConnectionSettings> settings)
    {
        _settings = settings.Value;
    }

    /// <inheritdoc />
    public async Task<bool> IsBlockedAsync(string host, CancellationToken cancellationToken = default)
    {
        try
        {
            await ResolveAsync(host, cancellationToken);
            return false;
        }
        catch (InternalAddressException)
        {
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken = default)
    {
        // Dns refuses 0.0.0.0 and :: outright, so a literal address never goes through it.
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await LookUpAsync(host, cancellationToken);

        if (addresses.Length == 0)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }

        if (addresses.Any(IsRefused))
        {
            throw new InternalAddressException();
        }

        return addresses;
    }

    /// <inheritdoc />
    public async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken)
    {
        var addresses = await ResolveAsync(endPoint.Host, cancellationToken);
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

    /// <inheritdoc />
    public HttpMessageHandler CreateHttpHandler(DecompressionMethods decompression = DecompressionMethods.None)
    {
        return new SocketsHttpHandler
        {
            AutomaticDecompression = decompression,
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = (context, cancellationToken) => ConnectAsync(context.DnsEndPoint, cancellationToken)
        };
    }

    protected virtual Task<IPAddress[]> LookUpAsync(string host, CancellationToken cancellationToken)
    {
        return Dns.GetHostAddressesAsync(host, cancellationToken);
    }

    private bool IsRefused(IPAddress address)
    {
        if (_settings.AllowInternalAddresses && InternalAddress.IsPrivate(address))
        {
            return false;
        }

        return InternalAddress.IsInternal(address);
    }
}

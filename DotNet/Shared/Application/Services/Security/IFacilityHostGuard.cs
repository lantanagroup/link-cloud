using System.Net;
using System.Net.Sockets;

namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <summary>
/// Keeps a host that a facility user supplied from reaching internal addresses.
/// See dev-docs/facility-connection-tests.md.
/// </summary>
public interface IFacilityHostGuard
{
    /// <summary>
    /// Whether the host is refused. A host that doesn't resolve is not: connecting to it fails on its own.
    /// </summary>
    Task<bool> IsBlockedAsync(string host, CancellationToken cancellationToken = default);

    /// <summary>
    /// The host's addresses. Connect to these, not the name, which could resolve differently the next time.
    /// </summary>
    /// <exception cref="InternalAddressException">The host resolves to an internal address.</exception>
    /// <exception cref="SocketException">The host doesn't resolve.</exception>
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a connection to the addresses that <see cref="ResolveAsync"/> returns.
    /// </summary>
    /// <exception cref="InternalAddressException">The host resolves to an internal address.</exception>
    ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken);

    /// <summary>
    /// An HTTP handler that connects only through <see cref="ConnectAsync"/>, and follows no redirects and no proxy,
    /// either of which would take a request somewhere the guard didn't check.
    /// </summary>
    HttpMessageHandler CreateHttpHandler(DecompressionMethods decompression = DecompressionMethods.None);
}

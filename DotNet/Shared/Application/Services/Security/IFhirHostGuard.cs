using System.Net;

namespace LantanaGroup.Link.Shared.Application.Services.Security;

/// <summary>
/// Keeps a user-supplied FHIR server host from reaching internal addresses. See dev-docs/fhir-connection-test.md.
/// </summary>
public interface IFhirHostGuard
{
    /// <summary>
    /// Whether the host is refused. A host that doesn't resolve is not: connecting to it fails on its own.
    /// </summary>
    Task<bool> IsBlockedAsync(string host, CancellationToken cancellationToken = default);

    /// <summary>
    /// Connects to the addresses it checked, so the name can't resolve differently in between.
    /// </summary>
    /// <exception cref="HttpRequestException">The host resolves to an internal address.</exception>
    ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken);
}

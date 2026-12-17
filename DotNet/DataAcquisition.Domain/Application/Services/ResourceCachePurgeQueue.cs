using System.Threading.Channels;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services;

/// <summary>
/// Hands soft-delete cache purges to the background worker so the soft delete itself never waits on the cache.
/// </summary>
/// <remarks>
/// In-process: a request that has not been picked up when the pod stops is lost, and its cache entries are
/// left to the cache's own expiry. Running the soft delete again re-queues the purge.
/// </remarks>
public interface IResourceCachePurgeQueue
{
    /// <summary>Queues <paramref name="request"/>. False when the queue is full.</summary>
    bool TryEnqueue(ResourceCachePurgeRequest request);

    /// <summary>Reads requests as they arrive, until <paramref name="cancellationToken"/> is cancelled.</summary>
    IAsyncEnumerable<ResourceCachePurgeRequest> ReadAllAsync(CancellationToken cancellationToken);
}

/// <inheritdoc cref="IResourceCachePurgeQueue"/>
public sealed class ResourceCachePurgeQueue : IResourceCachePurgeQueue
{
    public const int Capacity = 1000;

    private readonly Channel<ResourceCachePurgeRequest> _channel = Channel.CreateBounded<ResourceCachePurgeRequest>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });

    public bool TryEnqueue(ResourceCachePurgeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _channel.Writer.TryWrite(request);
    }

    public IAsyncEnumerable<ResourceCachePurgeRequest> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}

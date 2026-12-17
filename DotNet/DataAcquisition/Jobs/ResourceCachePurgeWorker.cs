using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.DataAcquisition.Jobs;

/// <summary>
/// Runs the resource cache purges queued by soft deletes, one at a time.
/// </summary>
public class ResourceCachePurgeWorker : BackgroundService
{
    private readonly IResourceCachePurgeQueue _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ResourceCachePurgeWorker> _logger;

    public ResourceCachePurgeWorker(
        IResourceCachePurgeQueue queue,
        IServiceScopeFactory scopeFactory,
        ILogger<ResourceCachePurgeWorker> logger)
    {
        _queue = queue ?? throw new ArgumentNullException(nameof(queue));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var request in _queue.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var purgeService = scope.ServiceProvider.GetRequiredService<IResourceCachePurgeService>();
                    await purgeService.PurgeAsync(request, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // The soft delete has already committed. Whatever the purge left behind expires with the cache.
                    _logger.LogError(ex,
                        "Resource cache purge failed for {Scope} {Id}. Running the soft delete again queues it again.",
                        request.Scope,
                        request.Id.SanitizeForLog());
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Resource cache purge worker stopped; any purge still queued is left to cache expiry.");
        }
    }
}

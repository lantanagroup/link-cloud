using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services;

/// <summary>What a <see cref="ResourceCachePurgeRequest"/> is scoped to.</summary>
public enum ResourceCachePurgeScope
{
    /// <summary>Every correlation acquired for one report tracking ID.</summary>
    Report,

    /// <summary>Every correlation acquired for one facility.</summary>
    Facility
}

/// <summary>
/// Asks for the resource cache entries of the correlations behind a soft-deleted report, or facility, to be removed.
/// </summary>
public sealed record ResourceCachePurgeRequest(ResourceCachePurgeScope Scope, string Id)
{
    public static ResourceCachePurgeRequest ForReport(Guid reportTrackingId) =>
        new(ResourceCachePurgeScope.Report, reportTrackingId.ToString());

    public static ResourceCachePurgeRequest ForFacility(string facilityId) =>
        new(ResourceCachePurgeScope.Facility, facilityId);
}

/// <summary>What one purge examined and removed.</summary>
/// <param name="CorrelationsExamined">Distinct correlation IDs found for the report or facility.</param>
/// <param name="CorrelationsPurged">Correlations whose cache keys were sent for deletion.</param>
/// <param name="CorrelationsInUse">Correlations skipped because a log that is not soft-deleted still uses them.</param>
/// <param name="KeysDeleted">Cache keys in batches that were deleted without error.</param>
/// <param name="FailedBatches">Delete batches the cache rejected. Their keys are left to expire.</param>
public sealed record ResourceCachePurgeResult(
    int CorrelationsExamined,
    int CorrelationsPurged,
    int CorrelationsInUse,
    int KeysDeleted,
    int FailedBatches);

/// <summary>
/// Removes the resource cache entries that belong to soft-deleted acquisition logs.
/// </summary>
public interface IResourceCachePurgeService
{
    /// <summary>
    /// Removes the cache entries of every correlation the request names that no live log still uses.
    /// </summary>
    /// <remarks>
    /// A failure to delete from the cache is logged and counted, not thrown, so one bad batch does not stop the rest.
    /// A failure to read the logs, or cancellation, is thrown.
    /// </remarks>
    Task<ResourceCachePurgeResult> PurgeAsync(ResourceCachePurgeRequest request, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IResourceCachePurgeService"/>
/// <remarks>
/// A correlation owns up to two generations of keys, <c>{correlationId}</c> and one
/// <c>{correlationId}:{ResourceType}</c> per resource type acquired for it (see dev-docs/resource-cache.md).
/// <see cref="IResourceCache.DeleteAsync"/> removes exactly the keys it is given, so the resource types come from
/// the resource IDs recorded on the correlation's logs, which is also how the acquisition keys were listed when
/// they were advertised.
/// <para>
/// Sized for a facility with a very large number of patients: correlation IDs are read one keyset page at a
/// time and never all held at once, and deletes go out in small batches with bounded concurrency.
/// </para>
/// </remarks>
public class ResourceCachePurgeService : IResourceCachePurgeService
{
    public const int CorrelationPageSize = 500;
    public const int KeyBatchSize = 100;
    public const int MaxConcurrentDeletes = 4;

    private readonly DataAcquisitionDbContext _dbContext;
    private readonly IResourceCache _resourceCache;
    private readonly ILogger<ResourceCachePurgeService> _logger;

    public ResourceCachePurgeService(
        DataAcquisitionDbContext dbContext,
        IResourceCache resourceCache,
        ILogger<ResourceCachePurgeService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _resourceCache = resourceCache ?? throw new ArgumentNullException(nameof(resourceCache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<ResourceCachePurgeResult> PurgeAsync(
        ResourceCachePurgeRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Id))
        {
            throw new ArgumentException("A report tracking ID or facility ID is required.", nameof(request));
        }

        IQueryable<DataAcquisitionLog> scopedLogs = _dbContext.DataAcquisitionLogs.AsNoTracking();
        switch (request.Scope)
        {
            case ResourceCachePurgeScope.Report:
                if (!Guid.TryParse(request.Id, out var reportTrackingId))
                {
                    throw new ArgumentException("Report tracking ID must be a valid GUID.", nameof(request));
                }

                scopedLogs = scopedLogs.Where(l => l.ReportTrackingId == reportTrackingId);
                break;
            case ResourceCachePurgeScope.Facility:
                var facilityId = request.Id;
                scopedLogs = scopedLogs.Where(l => l.FacilityId == facilityId);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request), request.Scope, "Unknown purge scope.");
        }

        // Soft-deleted logs are included on purpose: a purge that was interrupted, or whose cache delete failed,
        // is finished by running the soft delete again.
        scopedLogs = scopedLogs.Where(l => l.CorrelationId != null && l.CorrelationId != "");

        int examined = 0, purged = 0, inUse = 0, keysDeleted = 0, failedBatches = 0;
        string? lastCorrelationId = null;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pageQuery = scopedLogs;
            if (lastCorrelationId != null)
            {
                var after = lastCorrelationId;
                pageQuery = pageQuery.Where(l => string.Compare(l.CorrelationId, after) > 0);
            }

            var page = await pageQuery
                .Select(l => l.CorrelationId!)
                .Distinct()
                .OrderBy(c => c)
                .Take(CorrelationPageSize)
                .ToListAsync(cancellationToken);

            if (page.Count == 0)
            {
                break;
            }

            lastCorrelationId = page[^1];

            // Blank IDs are skipped rather than turned into a key.
            var usable = page.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
            examined += usable.Count;

            // The same acquisition run can serve more than one report, so a correlation that a live log still
            // uses keeps its cache. Soft delete runs before the purge, so this is every log outside the request.
            var liveCorrelations = (await _dbContext.DataAcquisitionLogs.AsNoTracking()
                    .Where(l => !l.IsDeleted && usable.Contains(l.CorrelationId!))
                    .Select(l => l.CorrelationId!)
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

            var toPurge = usable.Where(c => !liveCorrelations.Contains(c)).ToList();
            inUse += usable.Count - toPurge.Count;
            if (toPurge.Count == 0)
            {
                continue;
            }

            var typesByCorrelation = (await _dbContext.DataAcquisitionLogResourceIds.AsNoTracking()
                    .Where(r => r.ResourceId.Contains("/") && toPurge.Contains(r.DataAcquisitionLog.CorrelationId!))
                    .Select(r => new
                    {
                        CorrelationId = r.DataAcquisitionLog.CorrelationId!,
                        ResourceType = r.ResourceId.Substring(0, r.ResourceId.IndexOf('/'))
                    })
                    .Distinct()
                    .ToListAsync(cancellationToken))
                .ToLookup(x => x.CorrelationId, x => x.ResourceType, StringComparer.Ordinal);

            var keys = new List<string>();
            foreach (var correlationId in toPurge)
            {
                keys.Add(correlationId);
                foreach (var resourceType in typesByCorrelation[correlationId].Where(t => !string.IsNullOrWhiteSpace(t)))
                {
                    keys.Add($"{correlationId}:{resourceType}");
                }
            }

            purged += toPurge.Count;

            var batches = keys.Chunk(KeyBatchSize).ToList();
            await Parallel.ForEachAsync(
                batches,
                new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentDeletes, CancellationToken = cancellationToken },
                async (batch, token) =>
                {
                    try
                    {
                        await _resourceCache.DeleteAsync(batch.ToList(), token);
                        Interlocked.Add(ref keysDeleted, batch.Length);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref failedBatches);
                        _logger.LogError(ex,
                            "Failed to purge {KeyCount} resource cache keys for {Scope} {Id}. The keys are left to expire. First key: {FirstKey}",
                            batch.Length,
                            request.Scope,
                            request.Id.SanitizeForLog(),
                            batch[0].SanitizeForLog());
                    }
                });

            if (page.Count < CorrelationPageSize)
            {
                break;
            }
        }

        var result = new ResourceCachePurgeResult(examined, purged, inUse, keysDeleted, failedBatches);

        if (failedBatches > 0)
        {
            _logger.LogWarning(
                "Resource cache purge for {Scope} {Id} finished with {FailedBatches} failed batch(es): {Examined} correlations examined, {Purged} purged, {InUse} still in use, {KeysDeleted} keys deleted.",
                request.Scope, request.Id.SanitizeForLog(), failedBatches, examined, purged, inUse, keysDeleted);
        }
        else
        {
            _logger.LogInformation(
                "Resource cache purge for {Scope} {Id} finished: {Examined} correlations examined, {Purged} purged, {InUse} still in use, {KeysDeleted} keys deleted.",
                request.Scope, request.Id.SanitizeForLog(), examined, purged, inUse, keysDeleted);
        }

        return result;
    }
}

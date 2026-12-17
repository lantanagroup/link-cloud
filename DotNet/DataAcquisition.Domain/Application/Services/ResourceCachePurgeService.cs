using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Medallion.Threading;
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
/// <param name="CorrelationsInUse">
/// Correlations skipped because a log that is not soft-deleted still uses them, or because their logs were being
/// written and the lock could not be taken in time. Running the purge again picks up the second kind.
/// </param>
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
/// what the correlation's logs recorded: the types each page cached as it was written (which covers an acquisition
/// that failed part way), the per-type counts saved with the resource ids, and, for logs saved before the counts
/// existed, the resource ids themselves.
/// <para>
/// Sized for a facility with a very large number of patients: correlation IDs are read one keyset page at a
/// time and never all held at once, every lookup by correlation seeks
/// <c>IX_DataAcquisitionLogs_CorrelationId_IsDeleted</c>, and deletes go out in small batches with bounded
/// concurrency.
/// </para>
/// <para>
/// A correlation is checked and deleted while holding <see cref="ResourceCacheCorrelationLock"/>, the lock log
/// creation holds while it writes the correlation's logs, so a report's logs cannot appear between the liveness
/// check and the delete.
/// </para>
/// </remarks>
public class ResourceCachePurgeService : IResourceCachePurgeService
{
    public const int CorrelationPageSize = 500;
    public const int CorrelationLockBatchSize = 100;
    public const int KeyBatchSize = 100;
    public const int MaxConcurrentDeletes = 4;
    private const int LegacyLogBatchSize = 100;

    /// <summary>
    /// A busy lock is not waited on. Waiting while holding locks already taken in the same batch can
    /// keep the first correlation locked longer than <c>PatientDataService</c> will wait to create logs.
    /// A correlation whose lock is busy is left for the next purge; cache expiry covers it until then.
    /// </summary>
    public static readonly TimeSpan LockWaitTimeout = TimeSpan.Zero;

    private readonly DataAcquisitionDbContext _dbContext;
    private readonly IResourceCache _resourceCache;
    private readonly IDistributedSemaphoreProvider _semaphoreProvider;
    private readonly ILogger<ResourceCachePurgeService> _logger;

    public ResourceCachePurgeService(
        DataAcquisitionDbContext dbContext,
        IResourceCache resourceCache,
        IDistributedSemaphoreProvider semaphoreProvider,
        ILogger<ResourceCachePurgeService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _resourceCache = resourceCache ?? throw new ArgumentNullException(nameof(resourceCache));
        _semaphoreProvider = semaphoreProvider ?? throw new ArgumentNullException(nameof(semaphoreProvider));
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
        // is finished by running it again.
        scopedLogs = scopedLogs.Where(l => l.CorrelationId != null && l.CorrelationId != "");

        var totals = new PurgeTotals();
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
            totals.Examined += usable.Count;

            // The same acquisition run can serve more than one report, so a correlation that a live log still
            // uses keeps its cache. This is every log outside the request that is not soft-deleted. The check is
            // repeated under the correlation's lock before anything is deleted; this pass only spares most
            // correlations the cost of taking a lock.
            var live = await FindLiveCorrelationsAsync(usable, cancellationToken);
            var candidates = usable.Where(c => !live.Contains(c)).ToList();
            totals.InUse += usable.Count - candidates.Count;

            foreach (var chunk in candidates.Chunk(CorrelationLockBatchSize))
            {
                await PurgeCorrelationsAsync(request, chunk, totals, cancellationToken);
            }

            if (page.Count < CorrelationPageSize)
            {
                break;
            }
        }

        var result = new ResourceCachePurgeResult(
            totals.Examined, totals.Purged, totals.InUse, totals.KeysDeleted, totals.FailedBatches);

        if (totals.FailedBatches > 0)
        {
            _logger.LogWarning(
                "Resource cache purge for {Scope} {Id} finished with {FailedBatches} failed batch(es): {Examined} correlations examined, {Purged} purged, {InUse} still in use, {KeysDeleted} keys deleted.",
                request.Scope, request.Id.SanitizeForLog(), totals.FailedBatches, totals.Examined, totals.Purged, totals.InUse, totals.KeysDeleted);
        }
        else
        {
            _logger.LogInformation(
                "Resource cache purge for {Scope} {Id} finished: {Examined} correlations examined, {Purged} purged, {InUse} still in use, {KeysDeleted} keys deleted.",
                request.Scope, request.Id.SanitizeForLog(), totals.Examined, totals.Purged, totals.InUse, totals.KeysDeleted);
        }

        return result;
    }

    /// <summary>
    /// Purges up to <see cref="CorrelationLockBatchSize"/> correlations while holding the locks that were free,
    /// taken in a fixed order. A lock that is not free is skipped instead of waited on, so a lock already held
    /// is not kept across another correlation's wait.
    /// </summary>
    private async Task PurgeCorrelationsAsync(
        ResourceCachePurgeRequest request,
        string[] correlationIds,
        PurgeTotals totals,
        CancellationToken cancellationToken)
    {
        var handles = new List<IDistributedSynchronizationHandle>(correlationIds.Length);
        try
        {
            var locked = new List<string>(correlationIds.Length);
            foreach (var correlationId in correlationIds.Order(StringComparer.Ordinal))
            {
                var handle = await _semaphoreProvider
                    .CreateSemaphore(ResourceCacheCorrelationLock.Name(correlationId), maxCount: 1)
                    .TryAcquireAsync(LockWaitTimeout, cancellationToken);

                if (handle == null)
                {
                    // Its logs are being written. Running the purge again, which a repeated soft delete or purge
                    // request does, picks it up; until then the cache's own expiry is the backstop.
                    totals.InUse++;
                    _logger.LogWarning(
                        "Resource cache purge for {Scope} {Id} skipped correlation {CorrelationId}: its lock was not free.",
                        request.Scope, request.Id.SanitizeForLog(), correlationId.SanitizeForLog());
                    continue;
                }

                handles.Add(handle);
                locked.Add(correlationId);
            }

            if (locked.Count == 0)
            {
                return;
            }

            // Log creation cannot add a log now, so this is the last word on whether a live log uses them.
            var live = await FindLiveCorrelationsAsync(locked, cancellationToken);
            var toPurge = locked.Where(c => !live.Contains(c)).ToList();
            totals.InUse += locked.Count - toPurge.Count;
            if (toPurge.Count == 0)
            {
                return;
            }

            var typesByCorrelation = await FindResourceTypesAsync(toPurge, cancellationToken);

            var keys = new List<string>();
            foreach (var correlationId in toPurge)
            {
                keys.Add(correlationId);
                foreach (var resourceType in typesByCorrelation[correlationId].Where(t => !string.IsNullOrWhiteSpace(t)))
                {
                    keys.Add($"{correlationId}:{resourceType}");
                }
            }

            totals.Purged += toPurge.Count;

            var keysDeleted = 0;
            var failedBatches = 0;
            await Parallel.ForEachAsync(
                keys.Chunk(KeyBatchSize).ToList(),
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

            totals.KeysDeleted += keysDeleted;
            totals.FailedBatches += failedBatches;
        }
        finally
        {
            foreach (var handle in handles)
            {
                await handle.DisposeAsync();
            }
        }
    }

    /// <summary>The correlations among <paramref name="correlationIds"/> that a log which is not soft-deleted uses.</summary>
    private async Task<HashSet<string>> FindLiveCorrelationsAsync(
        IReadOnlyCollection<string> correlationIds,
        CancellationToken cancellationToken)
    {
        var ids = correlationIds as List<string> ?? correlationIds.ToList();
        var live = await _dbContext.DataAcquisitionLogs.AsNoTracking()
            .Where(l => !l.IsDeleted && ids.Contains(l.CorrelationId!))
            .Select(l => l.CorrelationId!)
            .Distinct()
            .ToListAsync(cancellationToken);

        return live.ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The resource types whose <c>{correlationId}:{ResourceType}</c> keys each correlation may hold.
    /// </summary>
    /// <remarks>
    /// Every lookup starts from the correlation's logs through the correlation index. Types are read from the rows
    /// that are small (one per log and type) first; a log's resource ids, which can run to millions of rows, are
    /// read only for a log saved before per-type counts were stored.
    /// </remarks>
    private async Task<ILookup<string, string>> FindResourceTypesAsync(
        List<string> correlationIds,
        CancellationToken cancellationToken)
    {
        var found = new HashSet<(string CorrelationId, string ResourceType)>();

        // Written as each page was cached, so present even when the acquisition failed before saving its ids.
        var cached = await _dbContext.DataAcquisitionLogCachedResourceTypes.AsNoTracking()
            .Where(t => correlationIds.Contains(t.DataAcquisitionLog.CorrelationId!))
            .Select(t => new { CorrelationId = t.DataAcquisitionLog.CorrelationId!, t.ResourceType })
            .Distinct()
            .ToListAsync(cancellationToken);
        found.UnionWith(cached.Select(t => (t.CorrelationId, t.ResourceType)));

        // Saved with the resource ids once an acquisition succeeded.
        var counted = await _dbContext.DataAcquisitionLogResourceTypeCounts.AsNoTracking()
            .Where(c => correlationIds.Contains(c.DataAcquisitionLog.CorrelationId!))
            .Select(c => new { CorrelationId = c.DataAcquisitionLog.CorrelationId!, c.ResourceType })
            .Distinct()
            .ToListAsync(cancellationToken);
        found.UnionWith(counted.Select(c => (c.CorrelationId, c.ResourceType)));

        // Logs saved before counts were stored: resource ids but no count rows.
        var legacyLogs = await _dbContext.DataAcquisitionLogs.AsNoTracking()
            .Where(l => correlationIds.Contains(l.CorrelationId!)
                        && !_dbContext.DataAcquisitionLogResourceTypeCounts.Any(c => c.DataAcquisitionLogId == l.Id)
                        && _dbContext.DataAcquisitionLogResourceIds.Any(r => r.DataAcquisitionLogId == l.Id))
            .Select(l => new { l.Id, CorrelationId = l.CorrelationId! })
            .ToListAsync(cancellationToken);

        foreach (var batch in legacyLogs.Chunk(LegacyLogBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var logIds = batch.Select(l => l.Id).ToList();
            var correlationByLog = batch.ToDictionary(l => l.Id, l => l.CorrelationId);

            var types = await _dbContext.DataAcquisitionLogResourceIds.AsNoTracking()
                .Where(r => r.ResourceId.Contains("/") && logIds.Contains(r.DataAcquisitionLogId!.Value))
                .Select(r => new
                {
                    LogId = r.DataAcquisitionLogId!.Value,
                    ResourceType = r.ResourceId.Substring(0, r.ResourceId.IndexOf('/'))
                })
                .Distinct()
                .ToListAsync(cancellationToken);

            foreach (var type in types)
            {
                found.Add((correlationByLog[type.LogId], type.ResourceType));
            }
        }

        return found.ToLookup(x => x.CorrelationId, x => x.ResourceType, StringComparer.Ordinal);
    }

    private sealed class PurgeTotals
    {
        public int Examined;
        public int Purged;
        public int InUse;
        public int KeysDeleted;
        public int FailedBatches;
    }
}

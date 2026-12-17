using System.Diagnostics;
using DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Requests;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Domain;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Kafka;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Extensions;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.DataAcquisition.Domain.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Settings;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using Medallion.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RequestStatus = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.RequestStatus;
using QueryPhase = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.QueryPhase;
using ResourceType = Hl7.Fhir.Model.ResourceType;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Confluent.Kafka;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;

public interface IDataAcquisitionLogManager
{
    Task<DataAcquisitionLogModel> CreateAsync(CreateDataAcquisitionLogModel log, CancellationToken cancellationToken = default);
    Task<int> UpdateStatusBatchAsync(IEnumerable<long> ids, RequestStatus newStatus, CancellationToken cancellationToken = default);
    Task<int> CancelBulkAsync(IEnumerable<long> ids, int minAgeHours, CancellationToken cancellationToken = default);
    Task<(int requested, int cancelled)> CancelByFilterAsync(SearchDataAcquisitionLogRequest filter, int minAgeHours, CancellationToken cancellationToken = default);
    Task<List<DataAcquisitionLog>> GetLogsByIdsAsync(List<long> ids, CancellationToken cancellationToken = default);
    Task UpdateAsync(UpdateDataAcquisitionLogModel updateLog, CancellationToken cancellationToken = default);
    Task<int> UpdateStatusBatchAsync(IEnumerable<long> ids, RequestStatus newStatus, bool incrementRetry = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Records, before the resources are written, that a log is about to cache resources of these types, so a
    /// purge finds the cache keys even when the acquisition fails before it saves the log's resource ids.
    /// </summary>
    Task RecordCachedResourceTypesAsync(long logId, IEnumerable<string> resourceTypes, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft deletes every log for a facility. The resource cache is not touched: the caller asks for that with
    /// <see cref="RequestResourceCachePurgeByFacility"/> once the rest of the facility delete has succeeded.
    /// </summary>
    Task<int> SoftDeleteByFacilityAsync(string facilityId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Restores every soft-deleted log for a facility. The cache is not repopulated: restored logs must
    /// re-acquire their resources.
    /// </summary>
    Task<int> RestoreByFacilityAsync(string facilityId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Soft deletes every log for a report. The resource cache is not touched: the caller asks for that with
    /// <see cref="RequestResourceCachePurgeByReportTrackingId"/> once the rest of the report delete has succeeded.
    /// </summary>
    Task<int> SoftDeleteByReportTrackingIdAsync(string reportTrackingId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues removal of the resource cache entries of the correlations behind a facility's soft-deleted logs,
    /// except those a live log still uses. The purge is irreversible, so it is requested separately from the
    /// soft delete, after everything that can still roll the soft delete back has succeeded.
    /// </summary>
    /// <returns>False when the purge could not be queued, in which case the entries are left to expire.</returns>
    bool RequestResourceCachePurgeByFacility(string facilityId);

    /// <summary>
    /// Queues removal of the resource cache entries of the correlations behind a report's soft-deleted logs,
    /// except those a live log still uses. See <see cref="RequestResourceCachePurgeByFacility"/>.
    /// </summary>
    /// <returns>False when the purge could not be queued, in which case the entries are left to expire.</returns>
    bool RequestResourceCachePurgeByReportTrackingId(string reportTrackingId);

    /// <summary>
    /// Restores every soft-deleted log for a report. The cache is not repopulated: restored logs must
    /// re-acquire their resources.
    /// </summary>
    Task<int> RestoreByReportTrackingIdAsync(string reportTrackingId, CancellationToken cancellationToken = default);
    Task UpdateTailFlagForFacilityCorrelationIdReportTrackingId(List<long> logIds, string facilityId, string correlationId, string reportTrackingId, CancellationToken cancellationToken = default);
    Task ThrottleFacilityAcquisitions(string facilityId, DateTime executionDate, CancellationToken cancellationToken = default);
    Task<bool> TrySetLogStatusAsync(long logId, List<RequestStatus> validCurrentStatuses, RequestStatus newStatus, string? note = null, CancellationToken cancellationToken = default);
    Task<bool> TrySetLogToQueuedAsync(long logId, CancellationToken cancellationToken);
    Task<int> FailStalledQueuedLogsAsync(int stallMinutes, int maxBatches = 20, CancellationToken cancellationToken = default);
    Task<int> ResetStalledProcessingLogsAsync(int stallMinutes, int maxBatches = 20, CancellationToken cancellationToken = default);
    Task<int> SetMaxRetriesReachedWithNoteBatchAsync(IEnumerable<long> ids, string note, CancellationToken cancellationToken = default);
    Task<int> SetConfigurationMissingWithNoteBatchAsync(IEnumerable<long> ids, string note, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stamps the SiblingCount on all logs in a (FacilityId, CorrelationId, QueryPhase) group.
    /// Called once after all logs have been committed by CreateLogEntries.
    /// </summary>
    Task<int> StampSiblingCountAsync(string facilityId, string correlationId, QueryPhase queryPhase, int siblingCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically checks whether all sibling logs in a group are terminal
    /// and the SiblingCount matches. If so, claims the tail (<c>TailClaimedAt</c>)
    /// and returns the data needed to produce the Kafka message.
    /// <c>TailSent</c> is set later via <see cref="MarkTailSentAsync"/> after produce.
    /// Returns null if the group is not yet complete.
    /// </summary>
    Task<TailCompletionResult?> TryCompleteTailAsync(long completedLogId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the group TailSent after its status outcome and, on success, ResourcesAcquired are produced.
    /// </summary>
    Task MarkTailSentAsync(string facilityId, string correlationId, QueryPhase? queryPhase, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears a tail claim after finalize/produce fails so the safety-net poller
    /// can retry. Does not clear TailSent. No-op when <paramref name="queryPhase"/> is null.
    /// </summary>
    Task RevertTailSentAsync(string facilityId, string correlationId, QueryPhase? queryPhase, CancellationToken cancellationToken = default);
}

public class DataAcquisitionLogManager : IDataAcquisitionLogManager
{
    public readonly ILogger<DataAcquisitionLogManager> _logger;
    public readonly IDatabase _database;
    private readonly DataAcquisitionDbContext _dbContext;
    private readonly IDataAcquisitionLogQueries _logQueries;
    private readonly IDistributedSemaphoreProvider _distributedSemaphoreProvider;
    private readonly IAcquisitionStatusPublisher _statusPublisher;
    private readonly ICacheService? _cache;
    private readonly IResourceCachePurgeQueue? _resourceCachePurgeQueue;

    public DataAcquisitionLogManager(ILogger<DataAcquisitionLogManager> logger, IDatabase database, DataAcquisitionDbContext dbContext, IDataAcquisitionLogQueries logQueries, IDistributedSemaphoreProvider distributedSemaphoreProvider, IAcquisitionStatusPublisher statusPublisher, ICacheService? cache = null, IResourceCachePurgeQueue? resourceCachePurgeQueue = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _logQueries = logQueries;
        _distributedSemaphoreProvider = distributedSemaphoreProvider ?? throw new ArgumentNullException(nameof(distributedSemaphoreProvider));
        _statusPublisher = statusPublisher ?? throw new ArgumentNullException(nameof(statusPublisher));
        _cache = cache;
        _resourceCachePurgeQueue = resourceCachePurgeQueue;
    }

    public async Task<DataAcquisitionLogModel> CreateAsync(CreateDataAcquisitionLogModel model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);

        if (string.IsNullOrWhiteSpace(model.FacilityId))
        {
            throw new ArgumentNullException(nameof(model.FacilityId));
        }

        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.CreateAsync");
        activity?.SetTag(DiagnosticNames.FacilityId, model.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, model.CorrelationId);

        Guid? reportTrackingId = null;
        if (!string.IsNullOrWhiteSpace(model.ReportTrackingId))
        {
            if (!Guid.TryParse(model.ReportTrackingId, out var parsedReportTrackingId))
            {
                throw new ArgumentException("ReportTrackingId must be a valid GUID.", nameof(model.ReportTrackingId));
            }

            reportTrackingId = parsedReportTrackingId;
        }

        var log = new DataAcquisitionLog
        {
            Status = model.Status,
            FacilityId = model.FacilityId,
            QueryPhase = model.QueryPhase,
            ReferenceResourceType = model.ReferenceResourceType,
            FhirVersion = model.FhirVersion,
            QueryType = model.QueryType,
            FhirQueries = model.FhirQuery.Select(q => new FhirQuery
            {
                FacilityId = model.FacilityId,
                IsReference = q.IsReference,
                MeasureId = q.MeasureId,
                QueryParameters = q.QueryParameters,
                Paged = q.Paged,
                QueryType = q.QueryType,
                CensusPatientStatus = q.CensusPatientStatus,
                CensusTimeFrame = q.CensusTimeFrame,
                CensusListId = q.CensusListId,
                FhirQueryResourceTypes = q.ResourceTypes.Select(r => new FhirQueryResourceType
                {
                    ResourceType = r,
                }).ToList(),
                ResourceReferenceTypes = q.ResourceReferenceTypes.Select(r => new ResourceReferenceType
                {
                    FacilityId = model.FacilityId,
                    QueryPhase = r.QueryPhase,
                    ResourceType = r.ResourceType,
                }).ToList()
            }).ToList(),
            CompletionDate = null,
            CompletionTimeMilliseconds = null,
            ReportTrackingId = reportTrackingId,
            ExecutionDate = model.ExecutionDate,
            CorrelationId = model.CorrelationId,
            TraceId = model.TraceId,
            NoteEntries = (model.Notes ?? []).Select(n => new DataAcquisitionLogNote
            {
                Note = n,
                CreateDate = DateTime.UtcNow
            }).ToList(),
            Priority = model.Priority,
            TailSent = false,
            PatientId = model.PatientId,
            ReportableEvent = model.ReportableEvent,
            RetryAttempts = 0,
            IsCensus = model.IsCensus,
            CreateDate = DateTime.UtcNow,
            ModifyDate = DateTime.UtcNow,
            SiblingCount = model.SiblingCount,
        };

        await _database.DataAcquisitionLogRepository.AddAsync(log);
        await _database.SaveChangesAsync();

        return DataAcquisitionLogModel.FromDomain(log);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.DeleteAsync");
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, id);

        if (id == default)
        {
            throw new InvalidOperationException(nameof(id));
        }

        var log = await _database.DataAcquisitionLogRepository.GetAsync(id);

        if (log == null)
        {
            throw new NotFoundException($"No log found for id: {id}");
        }

        _database.DataAcquisitionLogRepository.Remove(log);
        await _database.DataAcquisitionLogRepository.SaveChangesAsync();
    }

    private const int SoftDeleteBatchSize = 1000;

    // Soft deletes all logs for a facility in batches to avoid large update locks
    public async Task<int> SoftDeleteByFacilityAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.SoftDeleteByFacilityAsync");
        activity?.SetTag(DiagnosticNames.FacilityId, facilityId);

        if (string.IsNullOrWhiteSpace(facilityId))
        {
            throw new ArgumentNullException(nameof(facilityId), "Facility ID cannot be null or empty.");
        }

        int totalUpdated = 0;
        int updated;

        do
        {
            updated = await _dbContext.DataAcquisitionLogs
                .Where(l => l.FacilityId == facilityId && !l.IsDeleted)
                .Take(SoftDeleteBatchSize)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.IsDeleted, true)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            totalUpdated += updated;
        }
        while (updated == SoftDeleteBatchSize);

        return totalUpdated;
    }

    public async Task<int> RestoreByFacilityAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.RestoreByFacilityAsync");
        activity?.SetTag(DiagnosticNames.FacilityId, facilityId);

        if (string.IsNullOrWhiteSpace(facilityId))
        {
            throw new ArgumentNullException(nameof(facilityId), "Facility ID cannot be null or empty.");
        }

        int totalUpdated = 0;
        int updated;

        do
        {
            updated = await _dbContext.DataAcquisitionLogs
                .Where(l => l.FacilityId == facilityId && l.IsDeleted)
                .Take(SoftDeleteBatchSize)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.IsDeleted, false)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            totalUpdated += updated;
        }
        while (updated == SoftDeleteBatchSize);

        return totalUpdated;
    }

    public async Task<int> SoftDeleteByReportTrackingIdAsync(string reportTrackingId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.SoftDeleteByReportTrackingIdAsync");
        activity?.SetTag(DiagnosticNames.ReportTrackingId, reportTrackingId);

        if (string.IsNullOrWhiteSpace(reportTrackingId))
        {
            throw new ArgumentNullException(nameof(reportTrackingId), "Report tracking ID cannot be null or empty.");
        }

        if (!Guid.TryParse(reportTrackingId, out var reportTrackingGuid))
        {
            throw new ArgumentException("Report tracking ID must be a valid GUID.", nameof(reportTrackingId));
        }

        int totalUpdated = 0;
        int updated;

        do
        {
            updated = await _dbContext.DataAcquisitionLogs
                .Where(l => l.ReportTrackingId == reportTrackingGuid && !l.IsDeleted)
                .Take(SoftDeleteBatchSize)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.IsDeleted, true)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            totalUpdated += updated;
        }
        while (updated == SoftDeleteBatchSize);

        return totalUpdated;
    }

    public bool RequestResourceCachePurgeByFacility(string facilityId)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
        {
            throw new ArgumentNullException(nameof(facilityId), "Facility ID cannot be null or empty.");
        }

        return RequestResourceCachePurge(ResourceCachePurgeRequest.ForFacility(facilityId));
    }

    public bool RequestResourceCachePurgeByReportTrackingId(string reportTrackingId)
    {
        if (string.IsNullOrWhiteSpace(reportTrackingId))
        {
            throw new ArgumentNullException(nameof(reportTrackingId), "Report tracking ID cannot be null or empty.");
        }

        if (!Guid.TryParse(reportTrackingId, out var reportTrackingGuid))
        {
            throw new ArgumentException("Report tracking ID must be a valid GUID.", nameof(reportTrackingId));
        }

        return RequestResourceCachePurge(ResourceCachePurgeRequest.ForReport(reportTrackingGuid));
    }

    /// <summary>
    /// Queues removal of the resource cache entries behind soft-deleted logs.
    /// </summary>
    /// <remarks>
    /// Never throws: the soft delete is the operation the caller asked for, and the cache has its own expiry for
    /// anything the purge does not remove. A purge that finds a live log on a correlation leaves it alone, so
    /// requesting one for logs that were restored in the meantime is harmless. Restoring logs does not come
    /// here, because it does not repopulate the cache.
    /// </remarks>
    private bool RequestResourceCachePurge(ResourceCachePurgeRequest request)
    {
        try
        {
            if (_resourceCachePurgeQueue == null)
            {
                _logger.LogWarning(
                    "Resource cache purge not queued for {Scope} {Id}: no purge queue is registered. The cache entries are left to expire.",
                    request.Scope,
                    request.Id.SanitizeForLog());
                return false;
            }

            if (!_resourceCachePurgeQueue.TryEnqueue(request))
            {
                _logger.LogWarning(
                    "Resource cache purge not queued for {Scope} {Id}: the purge queue is full. The cache entries are left to expire; request the purge again to queue it.",
                    request.Scope,
                    request.Id.SanitizeForLog());
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex,
                "Failed to queue the resource cache purge for {Scope} {Id}. The cache entries are left to expire.",
                request.Scope,
                request.Id.SanitizeForLog());
            return false;
        }
    }

    public async Task<int> RestoreByReportTrackingIdAsync(string reportTrackingId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.RestoreByReportTrackingIdAsync");
        activity?.SetTag(DiagnosticNames.ReportTrackingId, reportTrackingId);

        if (string.IsNullOrWhiteSpace(reportTrackingId))
        {
            throw new ArgumentNullException(nameof(reportTrackingId), "Report tracking ID cannot be null or empty.");
        }

        if (!Guid.TryParse(reportTrackingId, out var reportTrackingGuid))
        {
            throw new ArgumentException("Report tracking ID must be a valid GUID.", nameof(reportTrackingId));
        }

        int totalUpdated = 0;
        int updated;

        do
        {
            updated = await _dbContext.DataAcquisitionLogs
                .Where(l => l.ReportTrackingId == reportTrackingGuid && l.IsDeleted)
                .Take(SoftDeleteBatchSize)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.IsDeleted, false)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            totalUpdated += updated;
        }
        while (updated == SoftDeleteBatchSize);

        return totalUpdated;
    }

    public async Task UpdateAsync(UpdateDataAcquisitionLogModel updateLog, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.UpdateAsync");
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, updateLog.Id);

        if (updateLog.Id is null or 0)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Log ID cannot be zero or null");
            throw new InvalidOperationException("Log ID cannot be zero or null");
        }

        var logId = updateLog.Id.Value;
        var retryAttempts = updateLog.RetryAttempts;
        var resourceAcquiredIds = updateLog.ResourceAcquiredIds;
        var traceId = updateLog.TraceId;
        var executionDate = updateLog.ExecutionDate;
        var completionDate = updateLog.CompletionDate;
        var completionTimeMs = updateLog.CompletionTimeMilliseconds;
        var newNotes = updateLog.NewNotes;
        var status = updateLog.Status;
        var now = DateTime.UtcNow;

        if (completionTimeMs is not null)
            activity?.SetTag(DiagnosticNames.Duration, completionTimeMs);

        // 1. Scalar fields except Status (Status is published last, step 5)
        var updated = await _dbContext.DataAcquisitionLogs
            .Where(l => l.Id == logId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.RetryAttempts, l => retryAttempts ?? l.RetryAttempts)
                .SetProperty(l => l.TraceId, l => traceId ?? l.TraceId)
                .SetProperty(l => l.ExecutionDate, l => executionDate ?? l.ExecutionDate)
                .SetProperty(l => l.CompletionDate, l => completionDate ?? l.CompletionDate)
                .SetProperty(l => l.CompletionTimeMilliseconds, l => completionTimeMs ?? l.CompletionTimeMilliseconds)
                .SetProperty(l => l.ModifyDate, now),
            cancellationToken);

        if (updated == 0)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "Data acquisition log not found");
            throw new DataAcquisitionLogNotFoundException($"Data acquisition log with ID {logId} not found.");
        }

        // 2. Append-only notes ? never deletes existing notes (fixes data-loss on retry)
        if (newNotes is { Count: > 0 })
        {
            var noteRows = newNotes.Select(n => new DataAcquisitionLogNote
            {
                DataAcquisitionLogId = logId,
                Note = n,
                CreateDate = now
            }).ToList();

            _dbContext.DataAcquisitionLogNotes.AddRange(noteRows);
        }

        // 3. Persist resource IDs into the child table
        if (resourceAcquiredIds is { Count: > 0 })
        {
            // Delete old rows first (idempotent on re-process)
            await _dbContext.DataAcquisitionLogResourceIds
                .Where(r => r.DataAcquisitionLogId == logId)
                .ExecuteDeleteAsync(cancellationToken);

            var resourceRows = resourceAcquiredIds.Select(rid => new DataAcquisitionLogResourceId
            {
                DataAcquisitionLogId = logId,
                ResourceId = rid,
                CreateDate = now
            }).ToList();

            _dbContext.DataAcquisitionLogResourceIds.AddRange(resourceRows);

            // Always cleared, even when no old resource ids were found: the resource-id delete commits on its own,
            // so an update interrupted after it can leave old counts with no ids, and the retry must clear them.
            await _dbContext.DataAcquisitionLogResourceTypeCounts
                .Where(c => c.DataAcquisitionLogId == logId)
                .ExecuteDeleteAsync(cancellationToken);

            _dbContext.DataAcquisitionLogResourceTypeCounts.AddRange(resourceAcquiredIds.ToResourceTypeCounts(logId));
        }

        // 4. Single SaveChangesAsync for all pending note/resource inserts
        if (_dbContext.ChangeTracker.HasChanges())
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        // 5. Status last. A terminal status is what TryCompleteTailAsync waits for, and the tail builds
        // ResourcesAcquired.CacheKeys from this log's resource-id rows. Publishing the status before those
        // rows were saved let a sibling finishing at the same moment claim the tail without this log's
        // resource type, silently dropping it from the pipeline (run 24d4820a lost 27 Observations).
        if (status is not null)
        {
            await _dbContext.DataAcquisitionLogs
                .Where(l => l.Id == logId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.Status, status)
                    .SetProperty(l => l.ModifyDate, now),
                    cancellationToken);
        }

        // No reload here - hot path under load. Callers that need fresh state
        // should query explicitly.
    }

    public async Task<List<DataAcquisitionLog>> GetLogsByIdsAsync(List<long> ids, CancellationToken cancellationToken = default)
    {
        return await _database.DataAcquisitionLogRepository.FindAsync(x => ids.Contains(x.Id), cancellationToken);
    }

    // Types this instance has already recorded, so a log that caches many pages writes each type once.
    private readonly HashSet<(long LogId, string ResourceType)> _recordedCachedResourceTypes = new();

    public async Task RecordCachedResourceTypesAsync(long logId, IEnumerable<string> resourceTypes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resourceTypes);

        foreach (var resourceType in resourceTypes.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.Ordinal))
        {
            if (!_recordedCachedResourceTypes.Add((logId, resourceType)))
            {
                continue;
            }

            try
            {
                // HOLDLOCK makes the insert-if-missing safe when two workers cache the same type for a log at once.
                await _dbContext.Database.ExecuteSqlInterpolatedAsync(
                    $@"MERGE INTO [DataAcquisitionLogCachedResourceTypes] WITH (HOLDLOCK) AS target
                       USING (SELECT {logId} AS DataAcquisitionLogId, {resourceType} AS ResourceType) AS source
                       ON target.DataAcquisitionLogId = source.DataAcquisitionLogId AND target.ResourceType = source.ResourceType
                       WHEN NOT MATCHED THEN INSERT (DataAcquisitionLogId, ResourceType) VALUES (source.DataAcquisitionLogId, source.ResourceType);",
                    cancellationToken);
            }
            catch
            {
                _recordedCachedResourceTypes.Remove((logId, resourceType));
                throw;
            }
        }
    }

    public Task<int> UpdateStatusBatchAsync(IEnumerable<long> ids, RequestStatus newStatus, CancellationToken cancellationToken = default)
    {
        return UpdateStatusBatchAsync(ids, newStatus, incrementRetry: false, cancellationToken);
    }

    public async Task<int> UpdateStatusBatchAsync(IEnumerable<long> ids, RequestStatus newStatus, bool incrementRetry = false, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.UpdateStatusBatchAsync");
        var now = DateTime.UtcNow;

        var idList = ids.ToList();
        // High-speed bulk update without fetching entities.
        var updated = await _dbContext.DataAcquisitionLogs
            .Where(l => idList.Contains(l.Id))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.Status, newStatus)
                .SetProperty(l => l.RetryAttempts, l => incrementRetry ? l.RetryAttempts + 1 : l.RetryAttempts)
                .SetProperty(l => l.CompletionDate, l => newStatus == RequestStatus.Completed ? l.CompletionDate ?? now : l.CompletionDate)
                .SetProperty(l => l.ModifyDate, now),
                cancellationToken);
        if (updated > 0 && IsTerminalFailure(newStatus))
            await ReportCompletedFailuresAsync(idList, cancellationToken);
        return updated;
    }

    public async Task<int> CancelBulkAsync(IEnumerable<long> ids, int minAgeHours, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.CancelBulkAsync");

        var cancellableStatuses = RequestStatusExtensions.CancellableStatuses;

        var cancelledCount = 0;
        foreach (var batch in ids.Chunk(DataAcquisitionConstants.DatabaseSettings.MaxBulkIds))
        {
            var query = _dbContext.DataAcquisitionLogs
                .Where(l => batch.Contains(l.Id)
                    && l.Status != null
                    && cancellableStatuses.Contains(l.Status.Value));

            if (minAgeHours > 0)
                query = query.Where(l => l.CreateDate <= DateTime.UtcNow.AddHours(-minAgeHours));

            cancelledCount += await query
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.Status, RequestStatus.Cancelled)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);
            await ReportCompletedFailuresAsync(batch, cancellationToken);
        }

        return cancelledCount;
    }

    public async Task<(int requested, int cancelled)> CancelByFilterAsync(SearchDataAcquisitionLogRequest filter, int minAgeHours, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.CancelByFilterAsync");

        var cancellableStatuses = RequestStatusExtensions.CancellableStatuses;

        var query = _dbContext.DataAcquisitionLogs.AsQueryable();

        if (!filter.IncludeDeleted)
            query = query.Where(l => !l.IsDeleted);

        if (!string.IsNullOrEmpty(filter.FacilityId))
            query = query.Where(l => l.FacilityId == filter.FacilityId);

        if (!string.IsNullOrEmpty(filter.PatientId))
            query = query.Where(l => l.PatientId == filter.PatientId);

        if (!string.IsNullOrEmpty(filter.ReportTrackingId))
        {
            if (Guid.TryParse(filter.ReportTrackingId, out var filterReportTrackingGuid))
            {
                query = query.Where(l => l.ReportTrackingId == filterReportTrackingGuid);
            }
            else
            {
                query = query.Where(_ => false);
            }
        }

        if (!string.IsNullOrEmpty(filter.ResourceId))
            query = query.Where(l => l.ResourceIds.Any(r => r.ResourceId == filter.ResourceId));

        if (filter.QueryPhase.HasValue)
            query = query.Where(l => l.QueryPhase == filter.QueryPhase.Value);

        if (filter.QueryType.HasValue)
            query = query.Where(l => l.QueryType == filter.QueryType.Value);

        if (filter.AcquisitionPriority.HasValue)
            query = query.Where(l => l.Priority == filter.AcquisitionPriority.Value);

        if (filter.RequestStatuses != null && filter.RequestStatuses.Any())
            query = query.Where(l => l.Status != null && filter.RequestStatuses.Contains(l.Status.Value));

        if (!string.IsNullOrEmpty(filter.ResourceType))
        {
            var resourceType = Enum.Parse<ResourceType>(filter.ResourceType, ignoreCase: true);
            query = query.Where(l => l.FhirQueries.Any(q => q.FhirQueryResourceTypes.Any(r => r.ResourceType == resourceType)));
        }

        if (filter.CreatedBefore.HasValue)
            query = query.Where(l => l.CreateDate <= filter.CreatedBefore.Value);

        // Count all matching logs before applying eligibility filters
        var requested = await query.CountAsync(cancellationToken);

        // Get IDs of logs eligible for cancellation
        var eligibleQuery = query.Where(l => l.Status != null
            && cancellableStatuses.Contains(l.Status.Value));

        if (minAgeHours > 0)
            eligibleQuery = eligibleQuery.Where(l => l.CreateDate <= DateTime.UtcNow.AddHours(-minAgeHours));

        var eligibleIds = await eligibleQuery
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        var cancelled = 0;
        if (eligibleIds.Any())
        {
            // Batch cancellations to avoid exceeding MaxBulkIds per database call
            foreach (var batch in eligibleIds.Chunk(DataAcquisitionConstants.DatabaseSettings.MaxBulkIds))
            {
                cancelled += await _dbContext.DataAcquisitionLogs
                    .Where(l => batch.Contains(l.Id))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(l => l.Status, RequestStatus.Cancelled)
                        .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                        cancellationToken);
                await ReportCompletedFailuresAsync(batch, cancellationToken);
            }
        }

        return (requested, cancelled);
    }

    public async Task<List<DataAcquisitionLog>> GetPendingRequests(CancellationToken cancellationToken = default)
    {
        var resultSet = await _database.DataAcquisitionLogRepository.FindAsync(x => x.Status != null && x.Status == RequestStatus.Pending && x.ExecutionDate <= DateTime.UtcNow && x.CompletionDate == null);
        return resultSet.OrderBy(x => x.Priority).ToList();
    }

    public async Task UpdateTailFlagForFacilityCorrelationIdReportTrackingId(List<long> logIds, string facilityId, string correlationId, string reportTrackingId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.UpdateTailFlagForFacilityCorrelationIdReportTrackingId");
        activity?.SetTag(DiagnosticNames.FacilityId, facilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, correlationId);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, reportTrackingId);

        if (!Guid.TryParse(reportTrackingId, out var reportTrackingGuid))
        {
            throw new ArgumentException("Report tracking ID must be a valid GUID.", nameof(reportTrackingId));
        }

        if (logIds == null || logIds.Count == 0) return;

        var updated = await _dbContext.DataAcquisitionLogs
            .Where(l => logIds.Contains(l.Id)
                && l.FacilityId == facilityId
                && l.CorrelationId == correlationId
                && l.ReportTrackingId == reportTrackingGuid)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.TailSent, true)
                .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
            cancellationToken);

        if (updated == 0)
        {
            throw new NotFoundException($"Data acquisition logs with IDs {string.Join(", ", logIds)} not found.");
        }
    }

    public async Task ThrottleFacilityAcquisitions(string facilityId, DateTime executionDate, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.ThrottleFacilityAcquisitions");
        activity?.SetTag(DiagnosticNames.FacilityId, facilityId);

        var eligibleStatuses = new[] { RequestStatus.Failed, RequestStatus.Ready, RequestStatus.Pending };

        int updated;
        const int batchSize = 1000;

        do
        {
            updated = await _dbContext.DataAcquisitionLogs
                .Where(l => l.FacilityId == facilityId
                    && l.Status != null && eligibleStatuses.Contains(l.Status.Value)
                    && (l.ExecutionDate == null || l.ExecutionDate < executionDate))
                .Take(batchSize)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.ExecutionDate, executionDate)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                cancellationToken);
        }
        while (updated == batchSize);
    }

    public async Task<bool> TrySetLogStatusAsync(long logId, List<RequestStatus> validCurrentStatuses,
        RequestStatus newStatus,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.TrySetLogStatusAsync");
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, logId);
        var now = DateTime.UtcNow;

        int rowsAffected = await _dbContext.DataAcquisitionLogs
            .Where(l => l.Id == logId && l.Status != null && validCurrentStatuses.Contains(l.Status.Value))
            .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.Status, newStatus)
                    .SetProperty(l => l.CompletionDate, l => newStatus == RequestStatus.Completed ? l.CompletionDate ?? now : l.CompletionDate)
                    .SetProperty(l => l.ModifyDate, now),
                cancellationToken);

        if (rowsAffected > 0 && !string.IsNullOrWhiteSpace(note))
        {
            _dbContext.DataAcquisitionLogNotes.Add(new DataAcquisitionLogNote
            {
                DataAcquisitionLogId = logId,
                Note = note,
                CreateDate = now
            });
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        if (rowsAffected > 0 && IsTerminalFailure(newStatus))
            await ReportCompletedFailuresAsync([logId], cancellationToken);
        return rowsAffected > 0;
    }

    public async Task<bool> TrySetLogToQueuedAsync(long logId, CancellationToken cancellationToken)
    {
        return await TrySetLogStatusAsync(logId, [RequestStatus.Ready, RequestStatus.Pending], RequestStatus.Queued,
            cancellationToken: cancellationToken);
    }

    public async Task<int> FailStalledQueuedLogsAsync(int stallMinutes, int maxBatches = 20, CancellationToken cancellationToken = default)
    {
        var stallThreshold = DateTime.UtcNow.AddMinutes(-stallMinutes);
        int totalUpdated = 0;
        int batchesProcessed = 0;
        const int BatchSize = 100;

        while (batchesProcessed < maxBatches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batchIds = await _dbContext.DataAcquisitionLogs
                .Where(l => l.Status == RequestStatus.Queued && l.ModifyDate <= stallThreshold)
                .OrderBy(l => l.Id)
                .Select(l => l.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (batchIds.Count == 0)
                break;

            totalUpdated += await _dbContext.DataAcquisitionLogs
                .Where(l => batchIds.Contains(l.Id)
                    && l.Status == RequestStatus.Queued
                    && l.ModifyDate < stallThreshold)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.Status, RequestStatus.Failed)
                    .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            batchesProcessed++;
            if (batchIds.Count < BatchSize)
                break;
        }

        return totalUpdated;
    }

    public async Task<int> ResetStalledProcessingLogsAsync(int stallMinutes, int maxBatches = 20, CancellationToken cancellationToken = default)
    {
        var stallThreshold = DateTime.UtcNow.AddMinutes(-stallMinutes);
        int totalUpdated = 0;
        int batchesProcessed = 0;
        const int BatchSize = 100;

        while (batchesProcessed < maxBatches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var batchIds = await _dbContext.DataAcquisitionLogs
                .Where(l => l.Status == RequestStatus.Processing && l.ModifyDate <= stallThreshold)
                .OrderBy(l => l.Id)
                .Select(l => l.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);

            if (batchIds.Count == 0)
                break;

            totalUpdated += await _dbContext.DataAcquisitionLogs
                .Where(l => batchIds.Contains(l.Id)
                    && l.Status == RequestStatus.Processing
                    && l.ModifyDate < stallThreshold)
                .ExecuteUpdateAsync(setters => setters
                        .SetProperty(l => l.Status, RequestStatus.Pending)
                        .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                    cancellationToken);

            batchesProcessed++;
            if (batchIds.Count < BatchSize)
                break;
        }

        return totalUpdated;
    }

    public async Task<int> SetMaxRetriesReachedWithNoteBatchAsync(IEnumerable<long> ids, string note, CancellationToken cancellationToken = default)
    {
        return await SetTerminalStatusWithNoteBatchAsync(ids, RequestStatus.MaxRetriesReached, note, cancellationToken);
    }

    public async Task<int> SetConfigurationMissingWithNoteBatchAsync(IEnumerable<long> ids, string note, CancellationToken cancellationToken = default)
    {
        return await SetTerminalStatusWithNoteBatchAsync(ids, RequestStatus.ConfigurationMissing, note, cancellationToken);
    }

    private async Task<int> SetTerminalStatusWithNoteBatchAsync(IEnumerable<long> ids, RequestStatus status, string note, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.SetTerminalStatusWithNoteBatchAsync");

        var idList = ids as ICollection<long> ?? ids.ToList();

        int updated = await _dbContext.DataAcquisitionLogs
            .Where(l => idList.Contains(l.Id))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.Status, status)
                .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                cancellationToken);

        if (updated > 0)
        {
            var now = DateTime.UtcNow;
            var noteRows = idList.Select(id => new DataAcquisitionLogNote
            {
                DataAcquisitionLogId = id,
                Note = note,
                CreateDate = now
            });
            _dbContext.DataAcquisitionLogNotes.AddRange(noteRows);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await ReportCompletedFailuresAsync(idList, cancellationToken);
        }

        return updated;
    }

    private static bool IsTerminalFailure(RequestStatus status) => status is RequestStatus.MaxRetriesReached
        or RequestStatus.ConfigurationMissing or RequestStatus.Cancelled or RequestStatus.AccessDenied;

    /// <summary>
    /// Cancellation and scheduler-side terminal transitions have no worker completion callback.
    /// Check their affected groups now so a failed phase does not wait for tail recovery's age gate.
    /// The status change is already durable; failed sends leave the tail available for recovery.
    /// </summary>
    private async Task ReportCompletedFailuresAsync(IEnumerable<long> logIds, CancellationToken cancellationToken)
    {
        var ids = logIds.ToList();
        TailCompletionResult? tail = null;
        try
        {
            var candidates = await _dbContext.DataAcquisitionLogs.AsNoTracking()
                .Where(l => ids.Contains(l.Id) && !l.TailSent && l.SiblingCount != null && !l.IsCensus
                    && (l.QueryPhase == QueryPhase.Initial || l.QueryPhase == QueryPhase.Supplemental)
                    && (l.Status == RequestStatus.MaxRetriesReached || l.Status == RequestStatus.ConfigurationMissing
                        || l.Status == RequestStatus.Cancelled || l.Status == RequestStatus.AccessDenied))
                .GroupBy(l => new { l.FacilityId, l.CorrelationId, l.QueryPhase })
                .Select(g => g.Min(l => l.Id)).ToListAsync(cancellationToken);

            foreach (var id in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                tail = await TryCompleteTailAsync(id, cancellationToken);
                if (tail == null) continue;
                // A concurrent administrative retry may have changed the outcome after candidate selection.
                if (tail.IsSuccess)
                {
                    await RevertTailSentAsync(tail.FacilityId, tail.CorrelationId, tail.QueryPhase, cancellationToken);
                    tail = null;
                    continue;
                }
                var headers = new Headers();
                foreach (var report in tail.ResourcesAcquired.ScheduledReports)
                {
                    var mode = await ReportMetricsModeCache.TryGetAsync(_cache, tail.FacilityId,
                        report.ReportTrackingId, cancellationToken);
                    KafkaHeaderHelper.ApplyIfPerformance(headers, mode);
                }
                await _statusPublisher.PublishCompletionAsync(tail, headers, cancellationToken);
                await MarkTailSentAsync(tail.FacilityId, tail.CorrelationId, tail.QueryPhase, cancellationToken);
                tail = null;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (tail != null)
            {
                await TryReleaseTailClaimAsync(tail.FacilityId, tail.CorrelationId, tail.QueryPhase);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (tail != null)
            {
                await TryReleaseTailClaimAsync(tail.FacilityId, tail.CorrelationId, tail.QueryPhase);
            }
            _logger.LogError(ex, "Failed to report terminal acquisition outcome; tail recovery will retry.");
        }
    }

    private async Task TryReleaseTailClaimAsync(string facilityId, string correlationId, QueryPhase? queryPhase)
    {
        // Caller cancellation must not prevent releasing the claim. Bound cleanup independently
        // so its failure or timeout cannot replace the original cancellation exception.
        using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await RevertTailSentAsync(facilityId, correlationId, queryPhase, cleanupCts.Token);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to release failed acquisition tail claim; recovery will reclaim the lease.");
        }
    }

    public async Task<int> StampSiblingCountAsync(string facilityId, string correlationId, QueryPhase queryPhase, int siblingCount, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.StampSiblingCountAsync");
        activity?.SetTag(DiagnosticNames.FacilityId, facilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, correlationId);

        // SELECT the target IDs in ascending PK order first, then UPDATE by PK.
        // A broad WHERE-clause UPDATE acquires row/page locks in query-plan order (non-deterministic),
        // which can deadlock against any other concurrent UPDATE that touches overlapping pages.
        // Fetching IDs ordered by PK and then updating by PK ensures every caller acquires
        // locks in the same ascending order, eliminating the lock-ordering inversion that
        // causes deadlocks regardless of which other operation is running concurrently.
        var logIds = await _dbContext.DataAcquisitionLogs
            .Where(l => l.FacilityId == facilityId
                && l.CorrelationId == correlationId
                && l.QueryPhase == queryPhase
                && l.SiblingCount == null)
            .OrderBy(l => l.Id)
            .Select(l => l.Id)
            .ToListAsync(cancellationToken);

        if (logIds.Count == 0) return 0;

        return await _dbContext.DataAcquisitionLogs
            .Where(l => logIds.Contains(l.Id) && l.SiblingCount == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.SiblingCount, siblingCount)
                .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                cancellationToken);
    }

    public async Task<TailCompletionResult?> TryCompleteTailAsync(long completedLogId, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("DataAcquisitionLogManager.TryCompleteTailAsync");
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, completedLogId);

        var terminalStatuses = RequestStatusExtensions.TerminalStatuses;

        // Load group identity for the completed log (PK lookup)
        var groupInfo = await _dbContext.DataAcquisitionLogs.AsNoTracking()
            .Where(l => l.Id == completedLogId)
            .Select(l => new
            {
                l.FacilityId,
                l.CorrelationId,
                l.QueryPhase,
                l.SiblingCount,
            })
            .FirstOrDefaultAsync(cancellationToken);

        // Short-circuit: nothing to do if the log doesn't exist, SiblingCount
        // isn't stamped yet, or the group isn't fully terminal.
        if (groupInfo == null
            || groupInfo.SiblingCount == null
            || groupInfo.CorrelationId == null
            || groupInfo.QueryPhase == null)
        {
            return null;
        }

        // Acquire a per-group mutex so at most one worker evaluates tail completion
        // at a time for a given (FacilityId, CorrelationId, QueryPhase) group.
        // This prevents redundant competing COUNT + UPDATE calls from concurrent workers.
        var lockKey = $"da:tail:{groupInfo.FacilityId}:{groupInfo.CorrelationId}:{groupInfo.QueryPhase}";
        var semaphore = _distributedSemaphoreProvider.CreateSemaphore(lockKey, maxCount: 1);
        await using var handle = await semaphore.TryAcquireAsync(TimeSpan.FromSeconds(30), cancellationToken);
        if (handle == null)
        {
            // Another worker is already evaluating this group's tail.
            // TailMessageRecoveryJob will cover any missed tail.
            return null;
        }

        // Tail threshold is derived from the live count of stamped siblings rather
        // than the SiblingCount value on any single row. Same-phase reference logs
        // are added mid-flow and stamp ONLY their own row (single-row UPDATE) to
        // avoid deadlocking with this method's wide TailClaimedAt UPDATE; that means a
        // single row's SiblingCount can lag behind the true group size, but the
        // count of stamped rows is always authoritative.
        var stampedSiblingCount = await _dbContext.DataAcquisitionLogs.AsNoTracking()
            .CountAsync(l =>
                l.SiblingCount != null
                && l.CorrelationId != null
                && l.QueryPhase != null
                && l.FacilityId == groupInfo.FacilityId
                && l.CorrelationId == groupInfo.CorrelationId
                && l.QueryPhase == groupInfo.QueryPhase,
                cancellationToken);

        // Count terminal siblings. Include already-claimed (!TailSent) rows so a stale
        // claim can be re-evaluated after the lease.
        var terminalCount = await _dbContext.DataAcquisitionLogs.AsNoTracking()
            .CountAsync(l =>
                !l.TailSent
                && l.SiblingCount != null
                && l.CorrelationId != null
                && l.QueryPhase != null
                && l.FacilityId == groupInfo.FacilityId
                && l.CorrelationId == groupInfo.CorrelationId
                && l.QueryPhase == groupInfo.QueryPhase
                && l.Status != null
                && terminalStatuses.Contains(l.Status.Value),
                cancellationToken);

        if (terminalCount < stampedSiblingCount)
        {
            return null;
        }

        // Claim without setting TailSent. A sibling cannot win while TailClaimedAt is
        // inside the lease. After the lease, recovery can reclaim if produce never ran.
        var leaseCutoff = DateTime.UtcNow.Subtract(DataAcquisitionLog.TailClaimLease);
        var claimedAt = DateTime.UtcNow;
        var claimed = await _dbContext.DataAcquisitionLogs
            .Where(l =>
                l.FacilityId == groupInfo.FacilityId
                && l.CorrelationId == groupInfo.CorrelationId
                && l.QueryPhase == groupInfo.QueryPhase
                && l.SiblingCount != null
                && !l.TailSent
                && (l.TailClaimedAt == null || l.TailClaimedAt <= leaseCutoff))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.TailClaimedAt, claimedAt),
                cancellationToken);

        if (claimed == 0)
        {
            return null; // Another worker already claimed or sent the tail.
        }

        try
        {
            // Read the data we need for the tail Kafka message.
            var group = await _dbContext.DataAcquisitionLogs.AsNoTracking()
                .Where(l =>
                    l.FacilityId == groupInfo.FacilityId
                    && l.CorrelationId == groupInfo.CorrelationId
                    && l.QueryPhase == groupInfo.QueryPhase)
                .Select(l => new
                {
                    l.Id,
                    l.Status,
                    l.CompletionDate,
                    l.ModifyDate,
                    l.CreateDate,
                    l.CompletionTimeMilliseconds,
                    l.PatientId,
                    l.ReportableEvent,
                    l.TraceId,
                    ScheduledReport = l.ScheduledReportEntity != null ? new ScheduledReport
                    {
                        ReportTrackingId = l.ScheduledReportEntity.ReportTrackingId.ToString().ToLower(),
                        Frequency = l.ScheduledReportEntity.Frequency.HasValue ? l.ScheduledReportEntity.Frequency.Value : default,
                        StartDate = DateTime.SpecifyKind(l.ScheduledReportEntity.StartDate, DateTimeKind.Utc),
                        EndDate = DateTime.SpecifyKind(l.ScheduledReportEntity.EndDate, DateTimeKind.Utc),
                        ReportTypes = l.ScheduledReportEntity.ReportTypes != null
                            ? l.ScheduledReportEntity.ReportTypes.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList()
                            : new List<string>()
                    } : null,
                })
                .ToListAsync(cancellationToken);

            if (group.Count == 0)
            {
                await RevertTailSentAsync(groupInfo.FacilityId, groupInfo.CorrelationId!, groupInfo.QueryPhase, cancellationToken);
                return null;
            }

            var representative = group[0];
            var failedLogIds = group.Where(l => l.Status is RequestStatus.MaxRetriesReached
                    or RequestStatus.ConfigurationMissing or RequestStatus.Cancelled or RequestStatus.AccessDenied)
                .Select(l => l.Id).OrderBy(id => id).ToList();
            // Tail bookkeeping must not change ModifyDate: it is the occurrence time for terminal
            // outcomes (such as missing configuration) that have no CompletionDate.
            var timestamp = group.Max(l => new[] { l.CompletionDate, l.ModifyDate, l.CreateDate }.Max()!.Value);
            var processingTimes = group.Where(l => l.CompletionTimeMilliseconds.HasValue)
                .Select(l => l.CompletionTimeMilliseconds!.Value).ToList();

            // Candidate cache keys: resource types that had at least one ResourceId recorded.
            // ResourceId rows use "TypeName/id". Org-location strip can empty Encounter after
            // those ids are recorded; ResourcesAcquiredTailFinalizer drops keys that no longer
            // have cached resources so Normalization is never pointed at an empty location.
            var acquiredResourceTypes = await _dbContext.DataAcquisitionLogResourceIds
                .Join(_dbContext.DataAcquisitionLogs,
                    rid => rid.DataAcquisitionLogId,
                    l => l.Id,
                    (rid, l) => new { rid, l })
                .Where(x => x.l.FacilityId == groupInfo.FacilityId
                    && x.l.CorrelationId == groupInfo.CorrelationId
                    && x.l.QueryPhase == groupInfo.QueryPhase)
                .Select(x => x.rid.ResourceId.Substring(0, x.rid.ResourceId.IndexOf('/')))
                .Distinct()
                .ToListAsync(cancellationToken);

            return new TailCompletionResult
            {
                FacilityId = groupInfo.FacilityId,
                PatientId = representative.PatientId ?? "",
                CorrelationId = groupInfo.CorrelationId!,
                QueryPhase = groupInfo.QueryPhase,
                TraceParentId = representative.TraceId,
                FailedLogIds = failedLogIds,
                Timestamp = new DateTimeOffset(DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)),
                ProcessingTime = processingTimes.Count > 0 ? processingTimes.Sum() : null,
                ResourcesAcquired = new ResourcesAcquired
                {
                    QueryType = QueryPhaseUtilities.ToWireQueryType(groupInfo.QueryPhase),
                    ReportableEvent = representative.ReportableEvent ?? default,
                    ScheduledReports = group.Where(l => l.ScheduledReport != null)
                        .Select(l => l.ScheduledReport!).DistinctBy(r => r.ReportTrackingId).ToList(),
                    CacheKeys = acquiredResourceTypes
                        .Select(rt => $"{groupInfo.CorrelationId}:{rt}")
                        .Distinct()
                        .ToList()
                }
            };
        }
        catch (Exception ex)
        {
            try
            {
                // Cleanup must survive caller cancellation, but must not delay propagation indefinitely.
                using var cleanupCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await RevertTailSentAsync(groupInfo.FacilityId, groupInfo.CorrelationId!, groupInfo.QueryPhase, cleanupCts.Token);
            }
            catch (Exception revertEx)
            {
                _logger.LogError(
                    revertEx,
                    "Failed to revert tail claim after TryCompleteTailAsync failed for FacilityId={FacilityId}, CorrelationId={CorrelationId}. Original: {Message}",
                    groupInfo.FacilityId,
                    groupInfo.CorrelationId,
                    ex.Message);
            }

            throw;
        }
    }

    public async Task MarkTailSentAsync(
        string facilityId,
        string correlationId,
        QueryPhase? queryPhase,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(facilityId) || string.IsNullOrWhiteSpace(correlationId) || queryPhase is null)
        {
            return;
        }

        await _dbContext.DataAcquisitionLogs
            .Where(l =>
                l.FacilityId == facilityId
                && l.CorrelationId == correlationId
                && l.QueryPhase == queryPhase
                && !l.TailSent)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.TailSent, true)
                .SetProperty(l => l.ModifyDate, DateTime.UtcNow),
                cancellationToken);
    }

    public async Task RevertTailSentAsync(
        string facilityId,
        string correlationId,
        QueryPhase? queryPhase,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(facilityId) || string.IsNullOrWhiteSpace(correlationId) || queryPhase is null)
        {
            return;
        }

        await _dbContext.DataAcquisitionLogs
            .Where(l =>
                l.FacilityId == facilityId
                && l.CorrelationId == correlationId
                && l.QueryPhase == queryPhase
                && !l.TailSent)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(l => l.TailClaimedAt, (DateTime?)null),
                cancellationToken);
    }
}

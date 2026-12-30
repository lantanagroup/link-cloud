using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Shared.Application.Services.Security;
using System.Text.Json;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Utilities;
using LinqKit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SqlClientException = Microsoft.Data.SqlClient.SqlException;
using System.Diagnostics;
using System.Linq.Expressions;

namespace LantanaGroup.Link.Report.Domain.Managers
{
    public interface IReportEntryManager
    {
        /// <summary>
        /// One entry with the evidence behind its mapping indicators, for the per-patient drill-down.
        /// </summary>
        Task<ReportEntryDetailModel?> GetEntryDetail(Guid reportScheduleId, string patientId,
            CancellationToken cancellationToken = default);

        Task<ReportEntryModel?> GetEntry(Guid reportScheduleId, string patientId,
            CancellationToken cancellationToken = default);

        Task<ReportEntryModel> UpdateAsync(ReportEntryModel model, CancellationToken cancellationToken);

        Task<ReportEntryModel> AddAsync(ReportEntryModel model, CancellationToken cancellationToken);

        Task<ReportEntryModel> GetOrCreateAsync(ReportEntryModel model, CancellationToken cancellationToken);

        Task AddRangeAsync(IEnumerable<ReportEntryModel> models, CancellationToken cancellationToken);

        Task<List<ReportEntryModel>> FindAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default);

        Task<ReportEntryModel?> SingleOrDefaultAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default);

        Task<ReportEntryModel> UpdateAsyncWithConsumerResult(MeasureReportGeneratedValue consumerValue, CancellationToken cancellationToken = default);

        Task<ReportEntryModel> UpdateAsyncWithAggregateResult(ReportEntryModel model, AggregateResult aggregateResult,
            CancellationToken cancellationToken = default);

        Task<ReportEntryModel> UpdateAsyncNotReportableEntry(ReportEntryModel model,
            CancellationToken cancellationToken = default);

        Task<PagedConfigModel<ReportEntryModel>> SearchAsync(
            string? facilityId,
            string? patientId,
            Guid? reportScheduleId,
            List<ReportingStatus>? reportingStatuses,
            List<SubmissionStatus>? submissionStatuses,
            bool submissionStatusIsNull,
            string? reportType,
            string? sortBy,
            SortOrder? sortOrder,
            int pageSize,
            int pageNumber,
            CancellationToken cancellationToken = default,
            List<PatientReportingStatus>? patientReportingStatuses = null);

        Task<int> CountAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default);

        Task<ReportEntrySummary> GetSummaryByReportScheduleIdAsync(Guid reportScheduleId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Returns <c>true</c> when every entry for the given facility/schedule
        /// has reached a terminal reporting + submission status.
        /// Uses a lightweight scalar COUNT query — no entity materialisation.
        /// </summary>
        Task<bool> AreAllEntriesCompleteAsync(string facilityId, Guid reportScheduleId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Sums <see cref="ResourceCounts"/> for every measure report on this schedule, one row per
        /// resource type. Shared resources are already counted once per patient when the rows are written.
        /// </summary>
        Task<IReadOnlyList<ResourceTypeCount>> GetSubmittedResourceCountsAsync(Guid reportScheduleId,
            CancellationToken cancellationToken = default);
    }

    public class ReportEntryManager : IReportEntryManager
    {
        private readonly ReportDbContext _dbContext;
        private readonly IReportServiceMetrics _metrics;
        private readonly ILogger<ReportEntryManager> _logger;
        private readonly IReportScheduledManager _reportScheduledManager;

        public ReportEntryManager(ReportDbContext dbContext, IReportServiceMetrics metrics,
            ILogger<ReportEntryManager> logger, IReportScheduledManager reportScheduledManager)
        {
            _dbContext = dbContext;
            _metrics = metrics;
            _logger = logger;
            _reportScheduledManager = reportScheduledManager;
        }

        private record ReportEntryProjection(
            Guid Id,
            DateTime CreateDate,
            DateTime? ModifyDate,
            string FacilityId,
            Guid ReportScheduleId,
            string PatientId,
            ReportingStatus ReportingStatus,
            SubmissionStatus? SubmissionStatus,
            PatientReportingStatus? PatientReportingStatus,
            DateTime? PatientReportingStatusUpdatedOn,
            // Unbounded in storage, but one string, and blank unless the last status update carried a
            // failure. Read with the row so the grid can show why a patient failed without a call per patient.
            string? ErrorMessage,
            bool? ValidationPassed,
            long? ValidationMessageCount,
            DateTime? ValidationResultUpdatedOn,
            DateTime? SubmitReportDateTime,
            string? AggregateReportUri,
            string? AggregateReportBlobName,
            List<MeasureReportProjection> MeasureReports,
            MappingOutcomeProjection? MappingOutcome
        );

        /// <summary>
        /// The mapping outcome row for the entry, or null when no source has reported for the patient yet.
        /// </summary>
        /// <remarks>
        /// Left-joined. An inner join would drop every patient whose outcome row does not exist -- which is
        /// every patient of every report that ran before this feature, and any patient still in flight --
        /// silently shortening the grid rather than showing them as not yet evaluated.
        /// </remarks>
        /// <remarks>
        /// Deliberately excludes the two detail blobs. Both are unbounded nvarchar(max), and this
        /// projection backs the paged entry grid -- selecting them would transfer the whole evidence set
        /// for every row of every page only to discard it, and AcquisitionDetails grows with the distinct
        /// locations a patient touched. The per-patient drill-down reads them in its own targeted query.
        /// </remarks>
        private record MappingOutcomeProjection(
            MappingIndicatorStatus LocationOrgStatus,
            MappingIndicatorStatus EncounterMappingStatus,
            MappingIndicatorStatus HslocMappingStatus,
            DateTime? AcquisitionEvaluatedAt,
            DateTime? NormalizationEvaluatedAt
        );

        private record MeasureReportProjection(
            string? MeasureReportId,
            MeasureReportStatus Status,
            string ReportType,
            string? MeasureReportUri,
            string? MeasureReportFileName,
            List<ResourceCountProjection> ResourceCounts
        );

        private record ResourceCountProjection(string ResourceType, int ResourceCount);

        private static ReportEntryModel MapToModel(ReportEntryProjection proj)
        {
            return new ReportEntryModel
            {
                Id = proj.Id,
                CreateDate = proj.CreateDate,
                ModifyDate = proj.ModifyDate,
                FacilityId = proj.FacilityId,
                ReportScheduleId = proj.ReportScheduleId,
                PatientId = proj.PatientId,
                ReportingStatus = proj.ReportingStatus,
                SubmissionStatus = proj.SubmissionStatus,
                PatientReportingStatus = proj.PatientReportingStatus,
                PatientReportingStatusUpdatedOn = proj.PatientReportingStatusUpdatedOn is { } statusUpdatedOn
                    ? DateTime.SpecifyKind(statusUpdatedOn, DateTimeKind.Utc)
                    : null,
                ErrorMessage = proj.ErrorMessage,
                ValidationPassed = proj.ValidationPassed,
                ValidationMessageCount = proj.ValidationMessageCount,
                ValidationResultUpdatedOn = proj.ValidationResultUpdatedOn is { } validationUpdatedOn
                    ? DateTime.SpecifyKind(validationUpdatedOn, DateTimeKind.Utc)
                    : null,
                SubmitReportDateTime = proj.SubmitReportDateTime,
                AggregateReportUri = proj.AggregateReportUri,
                AggregateReportBlobName = proj.AggregateReportBlobName,
                LocationOrgStatus = proj.MappingOutcome?.LocationOrgStatus ?? MappingIndicatorStatus.NotEvaluated,
                EncounterMappingStatus = proj.MappingOutcome?.EncounterMappingStatus ?? MappingIndicatorStatus.NotEvaluated,

                // Resolved rather than copied: a patient whose encounters all fell outside the
                // organization is not in the report, so any code map result about them describes
                // resources the report never evaluates.
                HslocMappingStatus = MappingIndicatorView.ResolveHsloc(
                    proj.MappingOutcome?.HslocMappingStatus ?? MappingIndicatorStatus.NotEvaluated,
                    proj.MappingOutcome?.LocationOrgStatus ?? MappingIndicatorStatus.NotEvaluated),

                AcquisitionEvaluatedAt = proj.MappingOutcome?.AcquisitionEvaluatedAt,
                NormalizationEvaluatedAt = proj.MappingOutcome?.NormalizationEvaluatedAt,
                MeasureReports = proj.MeasureReports.Select(m => new EntryMeasureReportModel
                {
                    MeasureReportId = m.MeasureReportId,
                    Status = m.Status,
                    ReportType = m.ReportType,
                    MeasureReportUri = m.MeasureReportUri,
                    MeasureReportFileName = m.MeasureReportFileName,
                    ResourceCount = m.ResourceCounts.ToDictionary(rc => rc.ResourceType, rc => rc.ResourceCount)
                }).ToList()
            };
        }

        public async Task<ReportEntryDetailModel?> GetEntryDetail(Guid reportScheduleId, string patientId,
            CancellationToken cancellationToken = default)
        {
            var entry = await GetEntry(reportScheduleId, patientId, cancellationToken);

            if (entry is null)
            {
                return null;
            }

            var stored = await _dbContext.ReportEntryMappingOutcome
                .AsNoTracking()
                .Where(o => o.ReportScheduleId == reportScheduleId && o.PatientId == patientId)
                .Select(o => new
                {
                    o.AcquisitionDetails,
                    o.AcquisitionEvaluatedAt,
                    o.NormalizationDetails,
                    o.NormalizationEvaluatedAt
                })
                .FirstOrDefaultAsync(cancellationToken);

            var detail = new ReportEntryDetailModel
            {
                Id = entry.Id,
                CreateDate = entry.CreateDate,
                ModifyDate = entry.ModifyDate,
                FacilityId = entry.FacilityId,
                ReportScheduleId = entry.ReportScheduleId,
                PatientId = entry.PatientId,
                ReportingStatus = entry.ReportingStatus,
                SubmissionStatus = entry.SubmissionStatus,
                PatientReportingStatus = entry.PatientReportingStatus,
                PatientReportingStatusUpdatedOn = entry.PatientReportingStatusUpdatedOn,
                ErrorMessage = entry.ErrorMessage,
                ValidationPassed = entry.ValidationPassed,
                ValidationMessageCount = entry.ValidationMessageCount,
                ValidationResultUpdatedOn = entry.ValidationResultUpdatedOn,
                SubmitReportDateTime = entry.SubmitReportDateTime,
                AggregateReportUri = entry.AggregateReportUri,
                AggregateReportBlobName = entry.AggregateReportBlobName,
                MeasureReports = entry.MeasureReports,
                LocationOrgStatus = entry.LocationOrgStatus,
                EncounterMappingStatus = entry.EncounterMappingStatus,
                HslocMappingStatus = entry.HslocMappingStatus,
                AcquisitionEvaluatedAt = entry.AcquisitionEvaluatedAt,
                NormalizationEvaluatedAt = entry.NormalizationEvaluatedAt
            };

            // Keyed off the timestamp rather than the blob. A source that reported nothing to say still
            // stamps its timestamp, and its section should then be present-but-empty rather than absent --
            // absent means "this source has not answered", which is a different fact.
            if (stored?.AcquisitionEvaluatedAt is not null)
            {
                detail.Acquisition = Deserialize<AcquisitionMappingDetails>(
                    stored.AcquisitionDetails, reportScheduleId, patientId, "acquisition");
            }

            if (stored?.NormalizationEvaluatedAt is not null)
            {
                detail.Normalization = Deserialize<NormalizationMappingDetails>(
                    stored.NormalizationDetails, reportScheduleId, patientId, "normalization");
            }

            return detail;
        }

        /// <summary>
        /// Reads a stored detail blob into its typed model. The blob is storage, not the API contract, so
        /// a value that cannot be read is reported as absent rather than put on the wire as a string.
        /// </summary>
        private T? Deserialize<T>(string? json, Guid reportScheduleId, string patientId, string source)
            where T : class
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(json);
            }
            catch (JsonException exception)
            {
                _logger.LogWarning(
                    exception,
                    "Stored {Source} mapping details for report schedule {ReportScheduleId} patient {PatientId} could not be read; reporting them as absent.",
                    source, reportScheduleId, patientId.SanitizeForLog());

                return null;
            }
        }

        public async Task<ReportEntryModel?> GetEntry(Guid reportScheduleId, string patientId,
            CancellationToken cancellationToken = default)
        {
            var proj = await _dbContext.ReportEntry
                .Where(e => e.ReportScheduleId == reportScheduleId && e.PatientId == patientId)
                .Select(e => new ReportEntryProjection(
                    e.Id,
                    e.CreateDate,
                    e.ModifyDate,
                    e.FacilityId,
                    e.ReportScheduleId,
                    e.PatientId,
                    e.ReportingStatus,
                    e.SubmissionStatus,
                    e.PatientReportingStatus,
                    e.PatientReportingStatusUpdatedOn,
                    e.ErrorMessage,
                    e.ValidationPassed,
                    e.ValidationMessageCount,
                    e.ValidationResultUpdatedOn,
                    e.SubmitReportDateTime,
                    e.AggregateReportUri,
                    e.AggregateReportBlobName,
                    e.MeasureReports.Select(m => new MeasureReportProjection(
                        m.MeasureReportId,
                        m.Status,
                        m.ReportType,
                        m.MeasureReportUri,
                        m.MeasureReportFileName,
                        m.ResourceCounts.Select(rc => new ResourceCountProjection(rc.ResourceType, rc.ResourceCount))
                            .ToList()
                    )).ToList(),
                    _dbContext.ReportEntryMappingOutcome
                        .Where(o => o.ReportScheduleId == e.ReportScheduleId && o.PatientId == e.PatientId)
                        .Select(o => new MappingOutcomeProjection(
                            o.LocationOrgStatus,
                            o.EncounterMappingStatus,
                            o.HslocMappingStatus,
                            o.AcquisitionEvaluatedAt,
                            o.NormalizationEvaluatedAt))
                        .FirstOrDefault()
                ))
                .FirstOrDefaultAsync(cancellationToken);

            return proj == null ? null : MapToModel(proj);
        }

        public async Task<List<ReportEntryModel>> FindAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default)
        {
            var projList = await _dbContext.ReportEntry
                .Where(predicate)
                .Select(e => new ReportEntryProjection(
                    e.Id,
                    e.CreateDate,
                    e.ModifyDate,
                    e.FacilityId,
                    e.ReportScheduleId,
                    e.PatientId,
                    e.ReportingStatus,
                    e.SubmissionStatus,
                    e.PatientReportingStatus,
                    e.PatientReportingStatusUpdatedOn,
                    e.ErrorMessage,
                    e.ValidationPassed,
                    e.ValidationMessageCount,
                    e.ValidationResultUpdatedOn,
                    e.SubmitReportDateTime,
                    e.AggregateReportUri,
                    e.AggregateReportBlobName,
                    e.MeasureReports.Select(m => new MeasureReportProjection(
                        m.MeasureReportId,
                        m.Status,
                        m.ReportType,
                        m.MeasureReportUri,
                        m.MeasureReportFileName,
                        m.ResourceCounts.Select(rc => new ResourceCountProjection(rc.ResourceType, rc.ResourceCount))
                            .ToList()
                    )).ToList(),
                    _dbContext.ReportEntryMappingOutcome
                        .Where(o => o.ReportScheduleId == e.ReportScheduleId && o.PatientId == e.PatientId)
                        .Select(o => new MappingOutcomeProjection(
                            o.LocationOrgStatus,
                            o.EncounterMappingStatus,
                            o.HslocMappingStatus,
                            o.AcquisitionEvaluatedAt,
                            o.NormalizationEvaluatedAt))
                        .FirstOrDefault()
                ))
                .ToListAsync(cancellationToken);

            return projList.Select(MapToModel).ToList();
        }

        public async Task<ReportEntryModel?> SingleOrDefaultAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default)
        {
            var proj = await _dbContext.ReportEntry
                .Where(predicate)
                .Select(e => new ReportEntryProjection(
                    e.Id,
                    e.CreateDate,
                    e.ModifyDate,
                    e.FacilityId,
                    e.ReportScheduleId,
                    e.PatientId,
                    e.ReportingStatus,
                    e.SubmissionStatus,
                    e.PatientReportingStatus,
                    e.PatientReportingStatusUpdatedOn,
                    e.ErrorMessage,
                    e.ValidationPassed,
                    e.ValidationMessageCount,
                    e.ValidationResultUpdatedOn,
                    e.SubmitReportDateTime,
                    e.AggregateReportUri,
                    e.AggregateReportBlobName,
                    e.MeasureReports.Select(m => new MeasureReportProjection(
                        m.MeasureReportId,
                        m.Status,
                        m.ReportType,
                        m.MeasureReportUri,
                        m.MeasureReportFileName,
                        m.ResourceCounts.Select(rc => new ResourceCountProjection(rc.ResourceType, rc.ResourceCount))
                            .ToList()
                    )).ToList(),
                    _dbContext.ReportEntryMappingOutcome
                        .Where(o => o.ReportScheduleId == e.ReportScheduleId && o.PatientId == e.PatientId)
                        .Select(o => new MappingOutcomeProjection(
                            o.LocationOrgStatus,
                            o.EncounterMappingStatus,
                            o.HslocMappingStatus,
                            o.AcquisitionEvaluatedAt,
                            o.NormalizationEvaluatedAt))
                        .FirstOrDefault()
                ))
                .SingleOrDefaultAsync(cancellationToken);

            return proj == null ? null : MapToModel(proj);
        }

        public async Task<ReportEntryModel> UpdateAsync(ReportEntryModel model, CancellationToken cancellationToken)
        {
            var entity = await _dbContext.ReportEntry
                .Include(e => e.MeasureReports)
                .ThenInclude(m => m.ResourceCounts)
                .FirstOrDefaultAsync(e => e.Id == model.Id, cancellationToken);

            if (entity == null)
                throw new InvalidOperationException($"ReportEntry with Id {model.Id} not found");

            entity.ModifyDate = DateTime.UtcNow;
            entity.AggregateReportUri = model.AggregateReportUri;
            entity.AggregateReportBlobName = model.AggregateReportBlobName;
            string? reportingFrom = null;
            string? reportingTo = null;
            if (entity.ReportingStatus != model.ReportingStatus)
            {
                reportingFrom = entity.ReportingStatus.ToString();
                reportingTo = model.ReportingStatus.ToString();
            }
            entity.ReportingStatus = model.ReportingStatus;
            entity.SubmissionStatus = model.SubmissionStatus;
            entity.SubmitReportDateTime = model.SubmitReportDateTime;

            var existingMeasureReports = entity.MeasureReports.ToList();
            var measureTransitions = new List<(string From, string To)>();

            foreach (var measureModel in model.MeasureReports)
            {
                var existing = existingMeasureReports.FirstOrDefault(m => m.ReportType == measureModel.ReportType);
                if (existing == null)
                {
                    entity.MeasureReports.Add(new EntryMeasureReport
                    {
                        ReportType = measureModel.ReportType,
                        Status = measureModel.Status,
                        MeasureReportId = measureModel.MeasureReportId,
                        MeasureReportUri = measureModel.MeasureReportUri,
                        MeasureReportFileName = measureModel.MeasureReportFileName,
                        ResourceCounts = measureModel.ResourceCount.Select(kv => new ResourceCounts
                        {
                            ResourceType = kv.Key,
                            ResourceCount = kv.Value
                        }).ToList()
                    });
                }
                else
                {
                    if (existing.Status != measureModel.Status)
                    {
                        measureTransitions.Add((existing.Status.ToString(), measureModel.Status.ToString()));
                    }
                    existing.Status = measureModel.Status;
                    existing.MeasureReportId = measureModel.MeasureReportId;
                    existing.MeasureReportUri = measureModel.MeasureReportUri;
                    existing.MeasureReportFileName = measureModel.MeasureReportFileName;

                    var existingCounts = existing.ResourceCounts.ToList();
                    foreach (var count in measureModel.ResourceCount)
                    {
                        var ec = existingCounts.FirstOrDefault(c => c.ResourceType == count.Key);
                        if (ec == null)
                        {
                            existing.ResourceCounts.Add(new ResourceCounts
                            {
                                ResourceType = count.Key,
                                ResourceCount = count.Value
                            });
                        }
                        else
                        {
                            ec.ResourceCount = count.Value;
                            existingCounts.Remove(ec);
                        }
                    }

                    foreach (var orphan in existingCounts)
                        existing.ResourceCounts.Remove(orphan);

                    existingMeasureReports.Remove(existing);
                }
            }

            foreach (var orphan in existingMeasureReports)
                entity.MeasureReports.Remove(orphan);

            var newMeasures = entity.MeasureReports.Where(measure => measure.Id == 0).ToArray();
            if (newMeasures.Length > 0 && _dbContext.Database.CurrentTransaction is null
                && _dbContext.Database.CreateExecutionStrategy() is { RetriesOnFailure: true } strategy)
            {
                // Verify the SQL-generated keys from this attempt if the commit acknowledgment is lost.
                int[] insertedIds = [];
                await strategy.ExecuteInTransactionAsync(async token =>
                {
                    await PersistAsync(entity.FacilityId, token, acceptAllChangesOnSuccess: false);
                    insertedIds = newMeasures.Select(measure => _dbContext.Entry(measure).Property(m => m.Id).CurrentValue).ToArray();
                }, async token => await _dbContext.Set<EntryMeasureReport>().AsNoTracking()
                    .CountAsync(measure => insertedIds.Contains(measure.Id), token) == newMeasures.Length, cancellationToken);
                _dbContext.ChangeTracker.AcceptAllChanges();
            }
            else
            {
                await PersistAsync(entity.FacilityId, cancellationToken);
            }
            if (reportingFrom != null && reportingTo != null)
                _metrics.IncrementStatusTransition(entity.FacilityId, reportingFrom, reportingTo);
            foreach (var (from, to) in measureTransitions)
                _metrics.IncrementStatusTransition(entity.FacilityId, from, to);
            return model;
        }

        public async Task<ReportEntryModel> AddAsync(ReportEntryModel model, CancellationToken cancellationToken)
        {
            await AddRangeAsync(new[] { model }, cancellationToken);
            return model;
        }

        public async Task<ReportEntryModel> GetOrCreateAsync(ReportEntryModel model, CancellationToken cancellationToken)
        {
            var existing = await GetEntry(model.ReportScheduleId, model.PatientId, cancellationToken);
            if (existing != null)
            {
                return existing;
            }

            try
            {
                return await AddAsync(model, cancellationToken);
            }
            catch (DbUpdateException exception) when (IsSchedulePatientUniqueConstraintViolation(exception))
            {
                // The failed insert remains tracked as Added; clear it before loading the winning row.
                _dbContext.ChangeTracker.Clear();

                var concurrentEntry = await GetEntry(model.ReportScheduleId, model.PatientId, cancellationToken);
                if (concurrentEntry == null)
                {
                    throw;
                }

                return concurrentEntry;
            }
        }

        public async Task AddRangeAsync(IEnumerable<ReportEntryModel> models, CancellationToken cancellationToken)
        {
            if (models == null || !models.Any())
                return;

            var entities = new List<ReportEntry>();

            foreach (var model in models)
            {
                var entity = new ReportEntry
                {
                    Id = model.Id == Guid.Empty ? Guid.NewGuid() : model.Id,
                    CreateDate = DateTime.UtcNow,
                    FacilityId = model.FacilityId,
                    ReportScheduleId = model.ReportScheduleId,
                    PatientId = model.PatientId,
                    ReportingStatus = model.ReportingStatus,
                    SubmissionStatus = model.SubmissionStatus,
                    SubmitReportDateTime = model.SubmitReportDateTime,
                    AggregateReportUri = model.AggregateReportUri,
                    AggregateReportBlobName = model.AggregateReportBlobName
                };

                foreach (var measureModel in model.MeasureReports)
                {
                    var measureEntry = new EntryMeasureReport
                    {
                        ReportType = measureModel.ReportType,
                        Status = measureModel.Status,
                        MeasureReportId = measureModel.MeasureReportId,
                        MeasureReportUri = measureModel.MeasureReportUri,
                        MeasureReportFileName = measureModel.MeasureReportFileName
                    };

                    foreach (var rc in measureModel.ResourceCount)
                    {
                        measureEntry.ResourceCounts.Add(new ResourceCounts
                        {
                            ResourceType = rc.Key,
                            ResourceCount = rc.Value
                        });
                    }

                    entity.MeasureReports.Add(measureEntry);
                }

                entities.Add(entity);
            }

            await _dbContext.ExecuteInTransactionAsync(async token =>
            {
                await _dbContext.ReportEntry.AddRangeAsync(entities, token);
                _reportScheduledManager.RequestStatusRefresh(entities.Select(entry => entry.ReportScheduleId).Distinct().ToArray());
                await PersistAsync(entities[0].FacilityId, token);
            }, cancellationToken);

            var entityArray = entities.ToArray();
            int index = 0;
            foreach (var model in models)
            {
                model.Id = entityArray[index++].Id;
            }
        }

        private static bool IsSchedulePatientUniqueConstraintViolation(DbUpdateException exception)
        {
            for (Exception? current = exception; current != null; current = current.InnerException)
            {
                if (current is SqlClientException { Number: 2601 } sqlException
                    && sqlException.Message.Contains("IX_ReportEntries_Schedule_Patient", StringComparison.Ordinal))
                {
                    return true;
                }

                if (current is SqliteException
                    {
                        SqliteErrorCode: 19,
                        SqliteExtendedErrorCode: 2067
                    } sqliteException
                    && sqliteException.Message.Contains(
                        "ReportEntry.ReportScheduleId, ReportEntry.PatientId",
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private async Task PersistAsync(string facilityId, CancellationToken cancellationToken, bool acceptAllChangesOnSuccess = true)
        {
            if (!MetricsModeScope.IsPerformance)
            {
                await _dbContext.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
                return;
            }

            var started = Stopwatch.GetTimestamp();
            await _dbContext.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            _metrics.RecordPersistDuration(facilityId, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }

        public async Task<ReportEntryModel> UpdateAsyncWithConsumerResult(MeasureReportGeneratedValue consumerValue, CancellationToken cancellationToken = default)
        {
            var scheduleId = Guid.Parse(consumerValue.ReportTrackingId);
            // It's possible to receive a MeasureReportGenerated event for a
            // (schedule, patient) combination that does not yet have a
            // ReportEntry record — for example when a patient only has a
            // Discharge event (handled by QueryDispatch) without an Admit event
            // ever being processed by the Report service's PatientEventListener.
            // In that case create a new entry rather than failing the message.
            var model = await GetOrCreateAsync(new ReportEntryModel
            {
                PatientId = consumerValue.PatientId,
                FacilityId = consumerValue.FacilityId,
                ReportScheduleId = scheduleId,
                ReportingStatus = ReportingStatus.PatientIdentified,
                CreateDate = DateTime.UtcNow,
                MeasureReports = new List<EntryMeasureReportModel>()
            }, cancellationToken);

            var measureEntry = model.MeasureReports.FirstOrDefault(x => x.ReportType == consumerValue.ReportType);
            if (measureEntry == null)
            {
                measureEntry = new EntryMeasureReportModel
                {
                    ReportType = consumerValue.ReportType,
                    ResourceCount = new Dictionary<string, int>()
                };
                model.MeasureReports.Add(measureEntry);
            }

            measureEntry.MeasureReportId = consumerValue.MeasureReportId;
            measureEntry.MeasureReportFileName = consumerValue.MeasureReportBlobName;
            measureEntry.MeasureReportUri = consumerValue.MeasureReportURI;

            if (consumerValue.Reportable)
                measureEntry.Status = MeasureReportStatus.ReadyForValidation;
            else
                measureEntry.Status = MeasureReportStatus.NotReportable;

            return await UpdateAsync(model, cancellationToken);
        }

        public async Task<ReportEntryModel> UpdateAsyncWithAggregateResult(ReportEntryModel model,
            AggregateResult aggregateResult, CancellationToken cancellationToken = default)
        {
            model.AggregateReportUri = aggregateResult.Uri.AbsoluteUri;
            model.AggregateReportBlobName = aggregateResult.BlobName;
            model.ModifyDate = DateTime.UtcNow;

            foreach (var measureReportResult in aggregateResult.MeasureReportResults)
            {
                var measureEntry = model.MeasureReports.First(x => x.ReportType == measureReportResult.ReportType);
                measureEntry.ResourceCount = measureReportResult.ResourceCount;
            }

            return await UpdateAsync(model, cancellationToken);
        }

        public async Task<ReportEntryModel> UpdateAsyncNotReportableEntry(ReportEntryModel model,
            CancellationToken cancellationToken = default)
        {
            model.ReportingStatus = ReportingStatus.NotReportable;
            model.SubmissionStatus = SubmissionStatus.NotEligable;
            model.ModifyDate = DateTime.UtcNow;

            return await UpdateAsync(model, cancellationToken);
        }

        public async Task<int> CountAsync(Expression<Func<ReportEntry, bool>> predicate,
            CancellationToken cancellationToken = default)
        {
            return await _dbContext.ReportEntry
                .Where(predicate)
                .CountAsync(cancellationToken);
        }

        public async Task<PagedConfigModel<ReportEntryModel>> SearchAsync(
            string? facilityId,
            string? patientId,
            Guid? reportScheduleId,
            List<ReportingStatus>? reportingStatuses,
            List<SubmissionStatus>? submissionStatuses,
            bool submissionStatusIsNull,
            string? reportType,
            string? sortBy,
            SortOrder? sortOrder,
            int pageSize,
            int pageNumber,
            CancellationToken cancellationToken = default,
            List<PatientReportingStatus>? patientReportingStatuses = null)
        {
            Expression<Func<ReportEntry, bool>> predicate = x => true;

            if (!string.IsNullOrWhiteSpace(facilityId))
            {
                predicate = predicate.And(q => q.FacilityId == facilityId);
            }

            if (!string.IsNullOrWhiteSpace(patientId))
            {
                predicate = predicate.And(q => q.PatientId == patientId);
            }

            if (reportScheduleId != null && reportScheduleId != Guid.Empty)
            {
                var scheduleIsActive = await _dbContext.ReportSchedule
                    .AnyAsync(s => s.Id == reportScheduleId && s.IsDeleted != true, cancellationToken);

                if (!scheduleIsActive)
                    return new PagedConfigModel<ReportEntryModel>(new List<ReportEntryModel>(),
                        new PaginationMetadata(pageSize, pageNumber, 0));

                predicate = predicate.And(q => q.ReportScheduleId == reportScheduleId);
            }
            else
            {
                predicate = predicate.And(q =>
                    _dbContext.ReportSchedule.Any(s =>
                        s.Id == q.ReportScheduleId &&
                        s.IsDeleted != true &&
                        (string.IsNullOrWhiteSpace(facilityId) || s.FacilityId == facilityId)));
            }

            if (reportingStatuses != null && reportingStatuses.Count > 0)
            {
                predicate = predicate.And(q => reportingStatuses.Contains(q.ReportingStatus));
            }

            if (patientReportingStatuses != null && patientReportingStatuses.Count > 0)
            {
                // A patient from before the status existed has none, and matches no value asked for here.
                predicate = predicate.And(q => q.PatientReportingStatus != null &&
                                               patientReportingStatuses.Contains(q.PatientReportingStatus.Value));
            }

            Expression<Func<ReportEntry, bool>>? submissionPredicate = null;
            if (submissionStatusIsNull)
            {
                submissionPredicate = x => x.SubmissionStatus == null;
            }

            if (submissionStatuses != null && submissionStatuses.Count > 0)
            {
                Expression<Func<ReportEntry, bool>> p = x =>
                    x.SubmissionStatus != null && submissionStatuses.Contains(x.SubmissionStatus.Value);
                submissionPredicate = submissionPredicate == null ? p : submissionPredicate.Or(p);
            }

            if (submissionPredicate != null)
            {
                predicate = predicate.And(submissionPredicate);
            }

            if (!string.IsNullOrWhiteSpace(reportType))
            {
                predicate = predicate.And(q => q.MeasureReports.Any(a => a.ReportType == reportType));
            }

            IQueryable<ReportEntry> entityQuery = _dbContext.ReportEntry.Where(predicate);

            // EF Core keeps only the last OrderBy, so every sortable column needs its own case here.
            var orderedQuery = sortBy?.Trim().ToLowerInvariant() switch
            {
                "createdate" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.CreateDate)
                    : entityQuery.OrderBy(x => x.CreateDate),
                "facilityid" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.FacilityId)
                    : entityQuery.OrderBy(x => x.FacilityId),
                "patientid" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.PatientId)
                    : entityQuery.OrderBy(x => x.PatientId),
                "reportingstatus" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.ReportingStatus)
                    : entityQuery.OrderBy(x => x.ReportingStatus),
                "patientreportingstatus" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.PatientReportingStatus)
                    : entityQuery.OrderBy(x => x.PatientReportingStatus),
                "submissionstatus" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.SubmissionStatus)
                    : entityQuery.OrderBy(x => x.SubmissionStatus),
                "submitreportdatetime" => sortOrder == SortOrder.Descending
                    ? entityQuery.OrderByDescending(x => x.SubmitReportDateTime)
                    : entityQuery.OrderBy(x => x.SubmitReportDateTime),
                _ => entityQuery.OrderByDescending(x => x.CreateDate)
            };

            // Many patients share a status, and without a unique key a patient can repeat or go missing between pages.
            entityQuery = orderedQuery.ThenBy(x => x.Id);

            var query = entityQuery.Select(e => new ReportEntryProjection(
                e.Id,
                e.CreateDate,
                e.ModifyDate,
                e.FacilityId,
                e.ReportScheduleId,
                e.PatientId,
                e.ReportingStatus,
                e.SubmissionStatus,
                e.PatientReportingStatus,
                e.PatientReportingStatusUpdatedOn,
                e.ErrorMessage,
                e.ValidationPassed,
                e.ValidationMessageCount,
                e.ValidationResultUpdatedOn,
                e.SubmitReportDateTime,
                e.AggregateReportUri,
                e.AggregateReportBlobName,
                e.MeasureReports.Select(m => new MeasureReportProjection(
                    m.MeasureReportId,
                    m.Status,
                    m.ReportType,
                    m.MeasureReportUri,
                    m.MeasureReportFileName,
                    m.ResourceCounts.Select(rc => new ResourceCountProjection(rc.ResourceType, rc.ResourceCount))
                        .ToList()
                )).ToList(),
                _dbContext.ReportEntryMappingOutcome
                    .Where(o => o.ReportScheduleId == e.ReportScheduleId && o.PatientId == e.PatientId)
                    .Select(o => new MappingOutcomeProjection(
                        o.LocationOrgStatus,
                        o.EncounterMappingStatus,
                        o.HslocMappingStatus,
                        o.AcquisitionEvaluatedAt,
                        o.NormalizationEvaluatedAt))
                    .FirstOrDefault()
            ));

            var projList = await query
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            var results = projList.Select(MapToModel).ToList();

            var totalCount = await _dbContext.ReportEntry
                .Where(predicate)
                .LongCountAsync(cancellationToken);

            return new PagedConfigModel<ReportEntryModel>(results,
                new PaginationMetadata(pageSize, pageNumber, totalCount));
        }

        public async Task<ReportEntrySummary> GetSummaryByReportScheduleIdAsync(Guid reportScheduleId,
            CancellationToken cancellationToken = default)
        {
            var entries = await _dbContext.ReportEntry
                .Where(x => x.ReportScheduleId == reportScheduleId)
                .Select(e => new { e.ReportingStatus, e.SubmissionStatus, e.PatientReportingStatus, e.MeasureReports })
                .ToListAsync(cancellationToken);

            var summary = new ReportEntrySummary();

            foreach (var entry in entries)
            {
                var reportingStatusKey = entry.ReportingStatus.ToString();
                if (summary.ReportingStatusCounts.ContainsKey(reportingStatusKey))
                    summary.ReportingStatusCounts[reportingStatusKey] = summary.ReportingStatusCounts.GetValueOrDefault(reportingStatusKey) + 1;
                else
                    summary.ReportingStatusCounts[reportingStatusKey] = 1;

                var submissionStatusKey = entry.SubmissionStatus.HasValue
                    ? entry.SubmissionStatus.Value.ToString()
                    : "Pending";

                if (summary.SubmissionStatusCounts.ContainsKey(submissionStatusKey))
                    summary.SubmissionStatusCounts[submissionStatusKey] = summary.SubmissionStatusCounts.GetValueOrDefault(submissionStatusKey) + 1;
                else
                    summary.SubmissionStatusCounts[submissionStatusKey] = 1;

                if (entry.PatientReportingStatus is { } patientReportingStatus)
                {
                    var statusKey = patientReportingStatus.ToString();
                    summary.PatientReportingStatusCounts[statusKey] =
                        summary.PatientReportingStatusCounts.GetValueOrDefault(statusKey) + 1;
                }

                if (entry.SubmissionStatus != SubmissionStatus.NotEligable)
                {
                    foreach (var measureReport in entry.MeasureReports)
                    {
                        if (summary.ReportTypeCounts.ContainsKey(measureReport.ReportType))
                            summary.ReportTypeCounts[measureReport.ReportType] = summary.ReportTypeCounts.GetValueOrDefault(measureReport.ReportType) + 1;
                        else
                            summary.ReportTypeCounts[measureReport.ReportType] = 1;
                    }
                }
            }

            // Report-wide resource types from the stored per-measure-report counts, grouped in the database.
            var typeCounts = await _dbContext.ReportEntry
                .Where(x => x.ReportScheduleId == reportScheduleId)
                .SelectMany(e => e.MeasureReports)
                .SelectMany(m => m.ResourceCounts)
                .GroupBy(rc => rc.ResourceType)
                .Select(g => new { ResourceType = g.Key, Total = g.Sum(rc => rc.ResourceCount) })
                .ToListAsync(cancellationToken);
            foreach (var row in typeCounts.Where(row => !string.IsNullOrWhiteSpace(row.ResourceType) && row.Total > 0))
                summary.ResourceTypeCounts[row.ResourceType] = row.Total;

            return summary;
        }

        private static readonly ReportingStatus[] TerminalReportingStatuses = ReportEntryTerminalStatuses.Reporting;

        private static readonly SubmissionStatus[] TerminalSubmissionStatuses = ReportEntryTerminalStatuses.Submission;

        public async Task<bool> AreAllEntriesCompleteAsync(string facilityId, Guid reportScheduleId,
            CancellationToken cancellationToken = default)
        {
            var incompleteCount = await _dbContext.ReportEntry
                .Where(e => e.FacilityId == facilityId
                         && e.ReportScheduleId == reportScheduleId
                         && !(
                             TerminalReportingStatuses.Contains(e.ReportingStatus)
                             && e.SubmissionStatus != null
                             && TerminalSubmissionStatuses.Contains(e.SubmissionStatus.Value)
                         ))
                .CountAsync(cancellationToken);

            return incompleteCount == 0;
        }

        public async Task<IReadOnlyList<ResourceTypeCount>> GetSubmittedResourceCountsAsync(Guid reportScheduleId,
            CancellationToken cancellationToken = default)
        {
            var rows = await (
                from count in _dbContext.ResourceCount.AsNoTracking()
                join measureReport in _dbContext.EntryMeasureReport.AsNoTracking()
                    on count.MeasureReportId equals measureReport.Id
                join entry in _dbContext.ReportEntry.AsNoTracking()
                    on measureReport.ReportEntryId equals entry.Id
                where entry.ReportScheduleId == reportScheduleId
                group count by count.ResourceType
                into grouped
                select new
                {
                    ResourceType = grouped.Key,
                    Count = grouped.Sum(count => count.ResourceCount)
                }).ToListAsync(cancellationToken);

            return rows
                .OrderBy(row => row.ResourceType, StringComparer.Ordinal)
                .Select(row => new ResourceTypeCount(row.ResourceType, row.Count))
                .ToList();
        }
    }
}

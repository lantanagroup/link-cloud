using LantanaGroup.Link.Report.Business.Queries;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using LinqKit;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;

namespace LantanaGroup.Link.Report.Domain.Managers
{
    public interface IReportScheduledManager
    {
        Task<ReportScheduleModel?> GetReportSchedule(string facilityid, Guid reportId, CancellationToken cancellationToken = default);

        Task<ReportScheduleModel> UpdateAsync(ReportScheduleModel model, CancellationToken cancellationToken);

        Task<ReportScheduleModel> AddAsync(ReportScheduleModel model, CancellationToken cancellationToken);
        Task<ReportScheduleModel> AddWithStatusRefreshAsync(ReportScheduleModel model, CancellationToken cancellationToken);

        /// <summary>Stages a status refresh request for each supplied schedule ID for the caller to persist with its changes.</summary>
        void RequestStatusRefresh(params Guid[] reportScheduleIds);

        Task<List<ReportScheduleModel>> FindAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default);

        Task<ReportScheduleModel?> SingleOrDefaultAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default);

        Task<ReportScheduleModel> SingleAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default);

        /// <param name="stuckBefore">
        /// When set, only stuck reports are returned: not finished, not soft-deleted (whatever
        /// <paramref name="includeDeleted"/> says), and with the creation date strictly before this moment. A
        /// report that is not ad hoc also needs its reporting period end strictly before it. Not finished means a
        /// report status of Pending. Pass <see cref="StuckReportRule.Cutoff"/>.
        /// </param>
        /// <param name="sortBy">
        /// CreateDate, FacilityId, ReportStartDate, ReportEndDate, Status or StuckSince, whatever the case. Any
        /// other value, or none, orders by creation date, newest first. StuckSince orders by the date each
        /// report became stuck, or would become stuck if it never finished, so it is meant to be used with
        /// <paramref name="stuckBefore"/>.
        /// </param>
        Task<PagedConfigModel<ReportScheduleModel>> SearchAsync(
            string? facilityId, Frequency? frequency, string? reportType,
            DateTime? reportStartDate, DateTime? reportEndDate,
            ScheduleStatus[]? statuses, bool? endOfReportPeriodJobHasRun,
            bool includeDeleted, string? sortBy, SortOrder? sortOrder,
            int pageSize, int pageNumber, CancellationToken cancellationToken = default,
            DateOnly? createDate = null, Guid? id = null, DateTimeOffset? stuckBefore = null,
            LifecycleReportStatus[]? reportStatuses = null);

        Task<ReportActivityCounts> GetActivityCountsAsync(
            int days,
            DateTime utcNow,
            IReadOnlyCollection<string>? includeFacilityIds,
            IReadOnlyCollection<string>? excludeFacilityIds,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Soft deletes (<paramref name="deleted"/> true) or restores the reports of a facility. A delete is
        /// refused with <see cref="FacilityReportsDeleteRefusedException"/> while a report is in progress, unless
        /// <paramref name="allowInProgress"/> is set, in which case those reports are aborted (stored as Canceled).
        /// </summary>
        Task UpdateReportsDeletedStatusForFacility(
            string facilityId, bool deleted, CancellationToken cancellationToken = default, bool allowInProgress = false);

        Task SoftDeleteByReportTrackingIdAsync(Guid reportTrackingId, CancellationToken cancellationToken = default, bool allowInProgress = false);
        Task RestoreByReportTrackingIdAsync(Guid reportTrackingId, CancellationToken cancellationToken = default);
        /// <param name="status">
        /// When set, only reports with this report status. A deleted report is matched on the status it reached,
        /// so Canceled gives aborted reports only, and a report with no report status matches nothing.
        /// </param>
        Task<PagedConfigModel<ReportSummaryApiModel>> GetReportSummaries(
            string? facilityId, LifecycleReportStatus? status, string? sortBy, SortOrder? sortOrder,
            int pageSize, int pageNumber, CancellationToken cancellationToken = default);

        Task<ReportSummaryApiModel?> GetReportSummary(string reportScheduleId, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// A facility's reports were not deleted because one of them cannot be cleaned up: it is in progress, or it
    /// has no report status. The message says which.
    /// </summary>
    public class FacilityReportsDeleteRefusedException(string message) : InvalidOperationException(message);

    public class ReportScheduledManager : IReportScheduledManager
    {
        private const int BatchSize = 100;

        private readonly ReportDbContext _context;
        private readonly ILogger<ReportScheduledManager> _logger;
        private readonly IQuartzJobHelper _quartzJobHelper;
        private readonly IReportPopulationManager _reportPopulationManager;

        public ReportScheduledManager(
            ReportDbContext context,
            ILogger<ReportScheduledManager> logger,
            IQuartzJobHelper quartzJobHelper,
            IReportPopulationManager reportPopulationManager)
        {
            _context = context;
            _logger = logger;
            _quartzJobHelper = quartzJobHelper;
            _reportPopulationManager = reportPopulationManager;
        }

        public async Task<ReportScheduleModel?> GetReportSchedule(string facilityid, Guid reportId, CancellationToken cancellationToken = default)
        {
            return await _context.ReportSchedule
                .Where(r => r.FacilityId == facilityid && r.Id == reportId && (!r.IsDeleted.HasValue || r.IsDeleted == false))
                .Select(r => new ReportScheduleModel
                {
                    Id = r.Id,
                    CreateDate = r.CreateDate,
                    ModifyDate = r.ModifyDate,
                    FacilityId = r.FacilityId,
                    ReportStartDate = r.ReportStartDate,
                    ReportEndDate = r.ReportEndDate,
                    SubmitReportDateTime = r.SubmitReportDateTime,
                    EnableSubmission = r.EnableSubmission,
                    EndOfReportPeriodJobHasRun = r.EndOfReportPeriodJobHasRun,
                    AdHocType = r.AdHocType,
                    Frequency = r.Frequency,
                    PayloadRootUri = r.PayloadRootUri,
                    NhsnOrgId = r.NhsnOrgId,
                    Status = r.Status,
                    ReportStatus = r.ReportStatus,
                    IsDeleted = r.IsDeleted,
                    CompletedDate = r.CompletedDate,
                    SoftDeletedDate = r.SoftDeletedDate,
                    RetentionStatus = r.RetentionStatus,
                    ReportTypes = r.ReportTypes.Select(rt => rt.ReportType).ToList()
                })
                .FirstOrDefaultAsync(cancellationToken);
        }

        public async Task<List<ReportScheduleModel>> FindAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default)
        {
            return await _context.ReportSchedule
                .Where(predicate)
                .Select(r => new ReportScheduleModel
                {
                    Id = r.Id,
                    CreateDate = r.CreateDate,
                    ModifyDate = r.ModifyDate,
                    FacilityId = r.FacilityId,
                    ReportStartDate = r.ReportStartDate,
                    ReportEndDate = r.ReportEndDate,
                    SubmitReportDateTime = r.SubmitReportDateTime,
                    EnableSubmission = r.EnableSubmission,
                    EndOfReportPeriodJobHasRun = r.EndOfReportPeriodJobHasRun,
                    AdHocType = r.AdHocType,
                    Frequency = r.Frequency,
                    PayloadRootUri = r.PayloadRootUri,
                    NhsnOrgId = r.NhsnOrgId,
                    Status = r.Status,
                    ReportStatus = r.ReportStatus,
                    IsDeleted = r.IsDeleted,
                    CompletedDate = r.CompletedDate,
                    SoftDeletedDate = r.SoftDeletedDate,
                    RetentionStatus = r.RetentionStatus,
                    ReportTypes = r.ReportTypes.Select(rt => rt.ReportType).ToList()
                })
                .ToListAsync(cancellationToken);
        }

        public async Task<ReportScheduleModel> SingleAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default)
        {
            return await SingleOrDefaultAsync(predicate, cancellationToken)
                ?? throw new InvalidOperationException("No ReportSchedule found matching the specified criteria.");
        }

        public async Task<ReportScheduleModel?> SingleOrDefaultAsync(Expression<Func<ReportSchedule, bool>> predicate, CancellationToken cancellationToken = default)
        {
            return await _context.ReportSchedule
                .Where(predicate)
                .Select(r => new ReportScheduleModel
                {
                    Id = r.Id,
                    CreateDate = r.CreateDate,
                    ModifyDate = r.ModifyDate,
                    FacilityId = r.FacilityId,
                    ReportStartDate = r.ReportStartDate,
                    ReportEndDate = r.ReportEndDate,
                    SubmitReportDateTime = r.SubmitReportDateTime,
                    EnableSubmission = r.EnableSubmission,
                    EndOfReportPeriodJobHasRun = r.EndOfReportPeriodJobHasRun,
                    AdHocType = r.AdHocType,
                    Frequency = r.Frequency,
                    PayloadRootUri = r.PayloadRootUri,
                    NhsnOrgId = r.NhsnOrgId,
                    Status = r.Status,
                    ReportStatus = r.ReportStatus,
                    IsDeleted = r.IsDeleted,
                    CompletedDate = r.CompletedDate,
                    SoftDeletedDate = r.SoftDeletedDate,
                    RetentionStatus = r.RetentionStatus,
                    ReportTypes = r.ReportTypes.Select(rt => rt.ReportType).ToList()
                })
                .SingleOrDefaultAsync(cancellationToken);
        }

        public async Task<ReportScheduleModel> UpdateAsync(ReportScheduleModel model, CancellationToken cancellationToken)
        {
            var entity = await _context.ReportSchedule
                .Include(r => r.ReportTypes)
                .FirstOrDefaultAsync(r => r.Id == model.Id, cancellationToken);

            if (entity == null)
                throw new InvalidOperationException($"ReportSchedule with Id {model.Id} not found");

            var now = DateTimeOffset.UtcNow;

            entity.ModifyDate = now.UtcDateTime;
            entity.FacilityId = model.FacilityId;
            entity.ReportStartDate = model.ReportStartDate;
            entity.ReportEndDate = model.ReportEndDate;
            entity.SubmitReportDateTime = model.SubmitReportDateTime;
            var enableSubmissionChanged = entity.EnableSubmission != model.EnableSubmission;
            entity.EnableSubmission = model.EnableSubmission;
            var wasClosed = entity.EndOfReportPeriodJobHasRun;
            var closesInThisUpdate = !wasClosed && model.EndOfReportPeriodJobHasRun;
            if (closesInThisUpdate || (wasClosed && enableSubmissionChanged))
            {
                RequestStatusRefresh(entity.Id);
            }
            entity.EndOfReportPeriodJobHasRun = model.EndOfReportPeriodJobHasRun;
            entity.AdHocType = model.AdHocType;
            entity.Frequency = model.Frequency;
            entity.PayloadRootUri = model.PayloadRootUri;
            entity.NhsnOrgId = model.NhsnOrgId;
            entity.Status = model.Status;
            // Only delete/restore operations change deletion state; this model may be stale.
            StampCompletedDate(entity, now);

            var existingTypes = entity.ReportTypes.ToList();

            foreach (var type in model.ReportTypes)
            {
                if (!existingTypes.Any(t => t.ReportType == type))
                {
                    entity.ReportTypes.Add(new ScheduleReportType { ReportType = type });
                }
            }

            foreach (var orphan in existingTypes.Where(t => !model.ReportTypes.Contains(t.ReportType)))
            {
                entity.ReportTypes.Remove(orphan);
            }

            // The query tracks changes, so concurrent deletion fields are not written back.
            await _context.SaveChangesAsync(cancellationToken);
            return await SingleAsync(r => r.Id == model.Id, cancellationToken);
        }

        public void RequestStatusRefresh(params Guid[] reportScheduleIds)
        {
            ArgumentNullException.ThrowIfNull(reportScheduleIds);
            _context.ReportScheduleStatusRefreshRequest.AddRange(reportScheduleIds.Select(scheduleId =>
                new ReportScheduleStatusRefreshRequest { ReportScheduleId = scheduleId }));
        }

        public Task<ReportScheduleModel> AddAsync(ReportScheduleModel model, CancellationToken cancellationToken)
            => AddAsync(model, requestStatusRefresh: false, cancellationToken);

        public Task<ReportScheduleModel> AddWithStatusRefreshAsync(ReportScheduleModel model, CancellationToken cancellationToken)
            => AddAsync(model, requestStatusRefresh: true, cancellationToken);

        private async Task<ReportScheduleModel> AddAsync(
            ReportScheduleModel model, bool requestStatusRefresh, CancellationToken cancellationToken)
        {
            var scheduleId = model.Id == Guid.Empty ? Guid.NewGuid() : model.Id;
            var createdAt = DateTime.UtcNow;
            // An ID from the incoming request could also be used by a competing creation.
            Func<CancellationToken, Task<bool>>? verifySucceeded = model.Id == Guid.Empty || model.GeneratedCreationId == scheduleId
                ? token => _context.ReportSchedule.AsNoTracking().AnyAsync(schedule => schedule.Id == scheduleId, token)
                : null;

            await _context.ExecuteInTransactionAsync(async token =>
            {
                var entity = new ReportSchedule
                {
                    Id = scheduleId,
                    CreateDate = createdAt,
                    FacilityId = model.FacilityId,
                    ReportStartDate = model.ReportStartDate,
                    ReportEndDate = model.ReportEndDate,
                    SubmitReportDateTime = model.SubmitReportDateTime,
                    EnableSubmission = model.EnableSubmission,
                    EndOfReportPeriodJobHasRun = model.EndOfReportPeriodJobHasRun,
                    AdHocType = model.AdHocType,
                    Frequency = model.Frequency,
                    PayloadRootUri = model.PayloadRootUri,
                    NhsnOrgId = model.NhsnOrgId,
                    Status = model.Status,
                    IsDeleted = model.IsDeleted
                };

                foreach (var type in model.ReportTypes)
                {
                    entity.ReportTypes.Add(new ScheduleReportType { ReportType = type });
                }

                await _context.AddAsync(entity, token);
                if (requestStatusRefresh)
                    RequestStatusRefresh(scheduleId);
                await _context.SaveChangesAsync(token);

                await _reportPopulationManager.AddWithReportScheduleAsync(ReportScheduleModel.FromEntity(entity), token);
                return scheduleId;
            }, cancellationToken, verifySucceeded: verifySucceeded);

            return await SingleAsync(schedule => schedule.Id == scheduleId, cancellationToken);
        }

        public async Task<PagedConfigModel<ReportScheduleModel>> SearchAsync(
            string? facilityId, Frequency? frequency, string? reportType,
            DateTime? reportStartDate, DateTime? reportEndDate,
            ScheduleStatus[]? statuses, bool? endOfReportPeriodJobHasRun,
            bool includeDeleted, string? sortBy, SortOrder? sortOrder,
            int pageSize, int pageNumber, CancellationToken cancellationToken = default,
            DateOnly? createDate = null, Guid? id = null, DateTimeOffset? stuckBefore = null,
            LifecycleReportStatus[]? reportStatuses = null)
        {
            Expression<Func<ReportSchedule, bool>> predicate = x => true;

            if (stuckBefore.HasValue)
            {
                // The same test as StuckReportRule.StuckSince, without date arithmetic in SQL. The creation date
                // must be before the cutoff for every report. An ad hoc report does not wait for its reporting
                // period to end, so that is all it needs (LEGLINK-2045). Any other report also needs its period
                // end before the cutoff: "the later of the two dates is before the cutoff" is the same as "both
                // are before it". CreateDate is stored in UTC without an offset. Not finished is a report status
                // of Pending; a report with no report status is not stuck.
                var cutoff = stuckBefore.Value.ToUniversalTime();
                var cutoffUtc = cutoff.UtcDateTime;

                predicate = predicate.And(q => q.ReportStatus == LifecycleReportStatus.Pending
                                               && (!q.IsDeleted.HasValue || q.IsDeleted == false)
                                               && q.CreateDate < cutoffUtc
                                               && (q.AdHocType != null || q.ReportEndDate < cutoff));
            }

            if (id.HasValue)
                predicate = predicate.And(q => q.Id == id.Value);

            if (!string.IsNullOrWhiteSpace(facilityId))
                predicate = predicate.And(q => q.FacilityId == facilityId);

            if (frequency.HasValue)
                predicate = predicate.And(q => q.Frequency == frequency.Value);

            if (!string.IsNullOrWhiteSpace(reportType))
                predicate = predicate.And(q => q.ReportTypes.Any(r => r.ReportType == reportType));

            if (reportStartDate.HasValue)
                predicate = predicate.And(q => q.ReportStartDate >= reportStartDate.Value);

            if (reportEndDate.HasValue)
                predicate = predicate.And(q => q.ReportEndDate <= reportEndDate.Value);

            if (createDate.HasValue)
            {
                var dayStart = createDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                var dayEnd = dayStart.AddDays(1);
                predicate = predicate.And(q => q.CreateDate >= dayStart && q.CreateDate < dayEnd);
            }

            if (statuses != null && statuses.Length > 0)
                predicate = predicate.And(q => statuses.Contains(q.Status));

            // A report with no report status yet (created before the status existed) matches none of them.
            if (reportStatuses != null && reportStatuses.Length > 0)
                predicate = predicate.And(q => q.ReportStatus.HasValue && reportStatuses.Contains(q.ReportStatus.Value));

            if (endOfReportPeriodJobHasRun.HasValue)
                predicate = predicate.And(q => q.EndOfReportPeriodJobHasRun == endOfReportPeriodJobHasRun.Value);

            if (!includeDeleted)
                predicate = predicate.And(q => !q.IsDeleted.HasValue || q.IsDeleted == false);

            var query = _context.ReportSchedule
                .Where(predicate)
                .Select(r => new ReportScheduleModel
                {
                    Id = r.Id,
                    CreateDate = r.CreateDate,
                    ModifyDate = r.ModifyDate,
                    FacilityId = r.FacilityId,
                    ReportStartDate = r.ReportStartDate,
                    ReportEndDate = r.ReportEndDate,
                    SubmitReportDateTime = r.SubmitReportDateTime,
                    EnableSubmission = r.EnableSubmission,
                    EndOfReportPeriodJobHasRun = r.EndOfReportPeriodJobHasRun,
                    AdHocType = r.AdHocType,
                    Frequency = r.Frequency,
                    PayloadRootUri = r.PayloadRootUri,
                    NhsnOrgId = r.NhsnOrgId,
                    Status = r.Status,
                    ReportStatus = r.ReportStatus,
                    // Counted here and not kept on the report: a report with a failed patient stays Pending
                    // until its period closes and every patient is final, so its own status cannot say that
                    // a patient has failed. Only this search fills it; the other reads of a report leave it
                    // null and do not pay for the count.
                    FailedPatientCount = r.ReportEntries.Count(e =>
                        e.PatientReportingStatus == PatientReportingStatus.Failed),
                    IsDeleted = r.IsDeleted,
                    CompletedDate = r.CompletedDate,
                    SoftDeletedDate = r.SoftDeletedDate,
                    RetentionStatus = r.RetentionStatus,
                    ReportTypes = r.ReportTypes.Select(rt => rt.ReportType).ToList()
                });

            if (!string.IsNullOrWhiteSpace(sortBy))
            {
                query = sortBy.ToLower() switch
                {
                    "createdate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(r => r.CreateDate) : query.OrderBy(r => r.CreateDate),
                    "facilityid" => sortOrder == SortOrder.Descending ? query.OrderByDescending(r => r.FacilityId) : query.OrderBy(r => r.FacilityId),
                    "reportstartdate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(r => r.ReportStartDate) : query.OrderBy(r => r.ReportStartDate),
                    "reportenddate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(r => r.ReportEndDate) : query.OrderBy(r => r.ReportEndDate),
                    "status" => sortOrder == SortOrder.Descending ? query.OrderByDescending(r => r.Status) : query.OrderBy(r => r.Status),
                    // Stored by name, so this is alphabetical. Many reports share a status; the id settles
                    // the order, or a page boundary could repeat one report and skip another.
                    "reportstatus" => sortOrder == SortOrder.Descending
                        ? query.OrderByDescending(r => r.ReportStatus).ThenByDescending(r => r.Id)
                        : query.OrderBy(r => r.ReportStatus).ThenBy(r => r.Id),
                    // Reports of one schedule share a reporting period end, so many tie on this date. The id
                    // settles the order, or a page boundary could repeat one report and skip another.
                    "stucksince" => sortOrder == SortOrder.Descending
                        ? query.OrderByDescending(StuckSinceOrder).ThenByDescending(r => r.Id)
                        : query.OrderBy(StuckSinceOrder).ThenBy(r => r.Id),
                    _ => query.OrderByDescending(r => r.CreateDate)
                };
            }
            else
            {
                query = query.OrderByDescending(r => r.CreateDate);
            }

            var totalCount = await query.CountAsync(cancellationToken);

            var results = await query
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            var metadata = new PaginationMetadata(pageSize, pageNumber, totalCount);

            return new PagedConfigModel<ReportScheduleModel>(results, metadata);
        }

        /// <summary>
        /// What the search orders by for <c>sortBy=StuckSince</c>: the date <see cref="StuckReportRule.StuckDate"/>
        /// counts the threshold from. The threshold is the same for every report, so this date orders
        /// reports exactly as their stuck dates do, with no date arithmetic in SQL. For an ad hoc report it is
        /// the creation date; for any other report it is the later of the creation date and the reporting period
        /// end.
        /// </summary>
        /// <remarks>
        /// Only for a query that runs in SQL Server. CreateDate is stored in UTC without an offset, and the cast
        /// there gives it an offset of zero, so it is compared with the reporting period end as the instant it
        /// is. The same cast in memory would read it as the machine's local time.
        /// </remarks>
        private static readonly Expression<Func<ReportScheduleModel, DateTimeOffset>> StuckSinceOrder =
            r => (r.AdHocType != null || (DateTimeOffset)r.CreateDate > r.ReportEndDate)
                ? (DateTimeOffset)r.CreateDate
                : r.ReportEndDate;

        public Task<ReportActivityCounts> GetActivityCountsAsync(
            int days,
            DateTime utcNow,
            IReadOnlyCollection<string>? includeFacilityIds,
            IReadOnlyCollection<string>? excludeFacilityIds,
            CancellationToken cancellationToken = default)
        {
            var query = ReportActivityCountQuery.Apply(
                _context.ReportSchedule.AsNoTracking(),
                includeFacilityIds,
                excludeFacilityIds);
            return ReportActivityCountQuery.ExecuteAsync(query, days, utcNow, cancellationToken);
        }

        public async Task UpdateReportsDeletedStatusForFacility(
            string facilityId,
            bool deleted,
            CancellationToken cancellationToken = default,
            bool allowInProgress = false)
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new ArgumentException("facilityId is required", nameof(facilityId));

            if (deleted)
                await SoftDeleteReportsForFacilityAsync(facilityId, allowInProgress, cancellationToken);
            else
                await RestoreReportsForFacilityAsync(facilityId, cancellationToken);
        }

        /// <summary>
        /// Soft deletes every report of a facility. This is the facility's version of cleaning up a report, and
        /// follows the same rule (see <see cref="ReportStatusRules"/>): a report that is in progress is not
        /// deleted, so the whole delete is refused while one is, and nothing is changed. Canceled is never
        /// written here unless the caller asks to delete reports in progress as well
        /// (<paramref name="allowInProgress"/>), which is an abort and is recorded as one.
        /// </summary>
        private async Task SoftDeleteReportsForFacilityAsync(string facilityId, bool allowInProgress, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;

            // The status is recalculated by a job every 30 seconds, so a report whose last patient has just
            // finished can still read Pending. Bring those up to date before deciding. Only reports with
            // patients: with none the calculation answers Completed, and a report only just generated has none.
            var readingInProgress = await _context.ReportSchedule
                .Where(r => r.FacilityId == facilityId && r.IsDeleted != true &&
                            r.ReportStatus == LifecycleReportStatus.Pending && r.EndOfReportPeriodJobHasRun &&
                            r.ReportEntries.Any())
                .Select(r => r.Id)
                .ToArrayAsync(cancellationToken);

            foreach (var ids in readingInProgress.Chunk(BatchSize))
            {
                await ReportScheduleStatusRollup.RefreshAsync(_context, ids, cancellationToken);
            }

            // Decided before anything is changed, so a refusal leaves every report and every job as it was.
            if (!allowInProgress)
            {
                var inProgress = await _context.ReportSchedule.CountAsync(
                    r => r.FacilityId == facilityId && r.IsDeleted != true &&
                         r.ReportStatus == LifecycleReportStatus.Pending && r.EndOfReportPeriodJobHasRun,
                    cancellationToken);
                if (inProgress > 0)
                    throw new FacilityReportsDeleteRefusedException(
                        $"The facility's reports cannot be deleted because {inProgress} report(s) are currently in progress.");

                var withoutStatus = await _context.ReportSchedule.CountAsync(
                    r => r.FacilityId == facilityId && r.IsDeleted != true && r.ReportStatus == null,
                    cancellationToken);
                if (withoutStatus > 0)
                    throw new FacilityReportsDeleteRefusedException(
                        $"The facility's reports cannot be deleted because {withoutStatus} report(s) have no report status.");
            }

            // A report still inside its reporting period has an end-of-period job waiting. Remove those first.
            var awaitingPeriodEnd = await _context.ReportSchedule
                .AsNoTracking()
                .Where(r => r.FacilityId == facilityId && r.IsDeleted != true &&
                            r.ReportStatus == LifecycleReportStatus.Pending && !r.EndOfReportPeriodJobHasRun)
                .ToListAsync(cancellationToken);

            // If the delete does not complete, whatever the reason, the jobs removed here are put back, so that
            // a report left in place still reaches the end of its period.
            var jobsRemoved = new List<ReportSchedule>();
            try
            {
                var quartzFailures = 0;
                foreach (var r in awaitingPeriodEnd)
                {
                    try
                    {
                        await _quartzJobHelper.DeleteJob(r.Id.ToString(), ReportConstants.MeasureReportSubmissionScheduler.Group, cancellationToken);
                        jobsRemoved.Add(r);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to delete Quartz job for report schedule {ReportScheduleId}", r.Id.SanitizeForLog());
                        quartzFailures++;
                    }
                }

                if (quartzFailures > 0)
                    throw new InvalidOperationException(
                        $"Failed to delete Quartz jobs for {quartzFailures} report schedule(s) for facility {facilityId}.");

                // One transaction, so a refusal part of the way through leaves no report deleted.
                await _context.ExecuteInTransactionAsync(
                    token => MarkReportsDeletedForFacilityAsync(facilityId, allowInProgress, now, token),
                    cancellationToken);
            }
            catch
            {
                await PutBackEndOfPeriodJobsAsync(jobsRemoved);
                throw;
            }
        }

        /// <summary>
        /// Marks every report of the facility that is not yet deleted as deleted. Runs inside the caller's
        /// transaction: when it throws, nothing it saved is kept.
        /// </summary>
        private async Task MarkReportsDeletedForFacilityAsync(string facilityId, bool allowInProgress, DateTimeOffset now, CancellationToken cancellationToken)
        {
            // Every report still not deleted is deleted in each pass, so the loop ends when none are left.
            List<ReportSchedule> batch;
            do
            {
                batch = await _context.ReportSchedule
                    .Where(r => r.FacilityId == facilityId && r.IsDeleted != true)
                    .Take(BatchSize)
                    .ToListAsync(cancellationToken);

                foreach (var r in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var inProgress = ReportStatusRules.IsInProgress(r.ReportStatus, r.EndOfReportPeriodJobHasRun);
                    if (!allowInProgress && (inProgress || r.ReportStatus is null))
                    {
                        // It started, or appeared, after the check made before anything was changed.
                        throw new FacilityReportsDeleteRefusedException(
                            $"The facility's reports cannot be deleted because report schedule {r.Id} " +
                            (inProgress ? "is currently in progress." : "has no report status."));
                    }

                    if (inProgress)
                    {
                        // Deleting a report that is in progress is an abort, and the report records it.
                        r.ReportStatus = LifecycleReportStatus.Canceled;
                    }

                    var awaitedPeriodEnd = ReportStatusRules.IsAwaitingPeriodEnd(r.ReportStatus, r.EndOfReportPeriodJobHasRun);
                    r.IsDeleted = true;
                    r.ModifyDate = now.UtcDateTime;
                    if (awaitedPeriodEnd)
                    {
                        // It has not finished, so the delete date is its retention clock.
                        r.SoftDeletedDate = now;
                    }
                    else
                    {
                        StampSoftDeletedDate(r, now);
                    }
                }

                // The reports were loaded in this transaction and are tracked, so SaveChanges writes only the
                // columns set above and cannot put back a retention status a cleanup set.
                if (batch.Count > 0)
                {
                    await _context.SaveChangesAsync(cancellationToken);
                }
            }
            while (batch.Count == BatchSize);
        }

        /// <summary>
        /// Puts back the end-of-period jobs a facility delete removed before it failed. Best effort: it is
        /// already handling a failure, so it is not cancelled with the request, and a job that cannot be put
        /// back is logged for an operator.
        /// </summary>
        /// <remarks>
        /// A job whose end date has passed is put back as well, at that date: Quartz fires a one-time trigger
        /// whose start has passed straight away. Leaving it out would leave the report waiting for an end of
        /// period that never comes.
        /// </remarks>
        private async Task PutBackEndOfPeriodJobsAsync(IReadOnlyCollection<ReportSchedule> reports)
        {
            foreach (var r in reports)
            {
                // An overdue job can have run between the delete reading the report and removing the job.
                // Running it a second time would repeat what it sends, so it is put back only while the report
                // still waits for it. When that cannot be read, the job is put back: a report left without its
                // job never reaches the end of its period.
                try
                {
                    var hasRun = await _context.ReportSchedule
                        .AsNoTracking()
                        .AnyAsync(schedule => schedule.Id == r.Id && schedule.EndOfReportPeriodJobHasRun, CancellationToken.None);
                    if (hasRun)
                    {
                        _logger.LogInformation(
                            "The end-of-period job of report schedule {ReportScheduleId} is not put back after a facility delete that did not complete: it has already run.",
                            r.Id.SanitizeForLog());
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Could not check whether the end-of-period job of report schedule {ReportScheduleId} has run. It is put back.",
                        r.Id.SanitizeForLog());
                }

                try
                {
                    await _quartzJobHelper.ScheduleJob<EndOfReportPeriodJob>(
                        new Dictionary<string, object>
                        {
                            { "ReportScheduleId", r.Id },
                            { "FacilityId", r.FacilityId }
                        },
                        r.ReportEndDate,
                        r.Id.ToString(),
                        ReportConstants.MeasureReportSubmissionScheduler.Group,
                        $"{r.Id}-{r.ReportEndDate}",
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "The end-of-period job of report schedule {ReportScheduleId} was removed by a facility delete that did not complete, and could not be put back. The report will not reach the end of its period until the job is scheduled again.",
                        r.Id.SanitizeForLog());
                }
            }
        }

        /// <summary>
        /// Restores the facility's deleted reports that <see cref="ReportStatusRules.CanRestore"/> allows: a
        /// report that had finished, and one still inside its reporting period. An aborted report (Canceled, or
        /// Pending with its end-of-period job run) and a report with no report status stay deleted.
        /// </summary>
        private async Task RestoreReportsForFacilityAsync(string facilityId, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;

            // A report still inside its reporting period needs its end-of-period job back.
            var awaitingPeriodEnd = await _context.ReportSchedule
                .Where(r => r.FacilityId == facilityId && r.IsDeleted == true &&
                            r.ReportStatus == LifecycleReportStatus.Pending && !r.EndOfReportPeriodJobHasRun)
                .ToListAsync(cancellationToken);

            var quartzFailures = 0;
            foreach (var r in awaitingPeriodEnd)
            {
                try
                {
                    if (r.ReportEndDate > DateTime.UtcNow)
                    {
                        await _quartzJobHelper.ScheduleJob<EndOfReportPeriodJob>(
                            new Dictionary<string, object>
                            {
                                { "ReportScheduleId", r.Id },
                                { "FacilityId", r.FacilityId }
                            },
                            r.ReportEndDate,
                            r.Id.ToString(),
                            ReportConstants.MeasureReportSubmissionScheduler.Group,
                            $"{r.Id}-{r.ReportEndDate}",
                            cancellationToken);
                    }
                    else
                    {
                        _logger.LogWarning("Skipping Quartz job re-schedule for report schedule {ReportScheduleId}: ReportEndDate {ReportEndDate} is in the past", r.Id.SanitizeForLog(), r.ReportEndDate);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to re-schedule Quartz job for report schedule {ReportScheduleId}", r.Id.SanitizeForLog());
                    quartzFailures++;
                }
            }

            if (quartzFailures > 0)
                throw new InvalidOperationException(
                    $"Failed to reschedule Quartz jobs for {quartzFailures} report schedule(s) for facility {facilityId}.");

            // Every report restored in a pass is no longer deleted, so the loop ends when none are left.
            List<ReportSchedule> batch;
            do
            {
                batch = await _context.ReportSchedule
                    .Where(r => r.FacilityId == facilityId && r.IsDeleted == true &&
                                (r.ReportStatus == LifecycleReportStatus.Completed ||
                                 r.ReportStatus == LifecycleReportStatus.CompletedNotSubmitted ||
                                 r.ReportStatus == LifecycleReportStatus.Failure ||
                                 (r.ReportStatus == LifecycleReportStatus.Pending && !r.EndOfReportPeriodJobHasRun)))
                    .Take(BatchSize)
                    .ToListAsync(cancellationToken);

                foreach (var r in batch)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    r.IsDeleted = false;
                    r.ModifyDate = now.UtcDateTime;
                    r.SoftDeletedDate = null;
                    RequestStatusRefresh(r.Id);
                }

                // The reports are tracked, so SaveChanges writes only the columns set above.
                if (batch.Count > 0)
                {
                    await _context.SaveChangesAsync(cancellationToken);
                }
            }
            while (batch.Count == BatchSize);
        }

        public async Task SoftDeleteByReportTrackingIdAsync(Guid reportTrackingId, CancellationToken cancellationToken = default, bool allowInProgress = false)
        {
            var entity = await _context.ReportSchedule
                .FirstOrDefaultAsync(r => r.Id == reportTrackingId && (!r.IsDeleted.HasValue || r.IsDeleted == false), cancellationToken);

            if (entity == null)
                throw new InvalidOperationException($"Report schedule with ID '{reportTrackingId}' not found.");

            // The status is recalculated by a job every 30 seconds, so a report whose last patient has just
            // finished can still read Pending. Deciding on that would refuse a clean-up that is allowed, or
            // record a finished report as Canceled, which cannot be undone. Bring the status up to date first.
            // Only when the report has patients: with none the calculation answers Completed, and a report
            // that was only just generated has none yet. That report is in progress, not finished.
            if (ReportStatusRules.IsInProgress(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun) &&
                await _context.ReportEntry.AnyAsync(entry => entry.ReportScheduleId == entity.Id, cancellationToken))
            {
                await ReportScheduleStatusRollup.RefreshAsync(_context, [entity.Id], cancellationToken);
                await _context.Entry(entity).ReloadAsync(cancellationToken);
            }

            // Decided from the report status and the end-of-period flag. See ReportStatusRules.
            if (!allowInProgress)
            {
                if (ReportStatusRules.IsInProgress(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun))
                    throw new InvalidOperationException($"Report schedule '{reportTrackingId}' is currently in progress and cannot be deleted.");

                if (!ReportStatusRules.CanCleanUp(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun, isDeleted: false))
                    throw new InvalidOperationException(
                        $"Report schedule '{reportTrackingId}' cannot be deleted: its report status is {entity.ReportStatus?.ToString() ?? "not recorded"}.");
            }

            // Still waiting for its period to end, so its end-of-period job is still scheduled.
            if (ReportStatusRules.IsAwaitingPeriodEnd(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun))
            {
                try
                {
                    await _quartzJobHelper.DeleteJob(entity.Id.ToString(), ReportConstants.MeasureReportSubmissionScheduler.Group, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete Quartz job for report schedule {ReportScheduleId}", entity.Id.SanitizeForLog());
                    throw new InvalidOperationException($"Failed to delete scheduled job for report schedule '{reportTrackingId}'.");
                }
            }

            var now = DateTimeOffset.UtcNow;

            // Deleting a report that is in progress is an abort, and the report records it: Canceled says
            // its work was stopped part way, which is why it cannot be restored. A report that is cleaned up
            // keeps the status it had reached. The status job skips deleted reports, so neither is recalculated.
            if (ReportStatusRules.IsInProgress(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun))
            {
                entity.ReportStatus = LifecycleReportStatus.Canceled;
            }

            // Tracked: SaveChanges writes only these columns, so a concurrent retention claim is kept.
            entity.IsDeleted = true;
            entity.ModifyDate = now.UtcDateTime;
            StampSoftDeletedDate(entity, now);
            await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task RestoreByReportTrackingIdAsync(Guid reportTrackingId, CancellationToken cancellationToken = default)
        {
            var entity = await _context.ReportSchedule
                .FirstOrDefaultAsync(r => r.Id == reportTrackingId && r.IsDeleted == true, cancellationToken);

            if (entity == null)
                throw new InvalidOperationException($"Soft-deleted report schedule with ID '{reportTrackingId}' not found.");

            // An aborted report (Canceled) stays deleted. So does one still stored as Pending with its
            // end-of-period job run, which is how a report aborted before Canceled was stored looks. See
            // ReportStatusRules.
            if (ReportStatusRules.RestoreBlockedReason(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun) is { } blockedReason)
                throw new InvalidOperationException(
                    $"{blockedReason} Report schedule '{reportTrackingId}' is {entity.ReportStatus?.ToString() ?? "not recorded"}.");

            // It was deleted while waiting for its period to end, so its end-of-period job was removed.
            if (ReportStatusRules.IsAwaitingPeriodEnd(entity.ReportStatus, entity.EndOfReportPeriodJobHasRun))
            {
                if (entity.ReportEndDate > DateTime.UtcNow)
                {
                    try
                    {
                        await _quartzJobHelper.ScheduleJob<EndOfReportPeriodJob>(
                            new Dictionary<string, object>
                            {
                                { "ReportScheduleId", entity.Id },
                                { "FacilityId", entity.FacilityId }
                            },
                            entity.ReportEndDate,
                            entity.Id.ToString(),
                            ReportConstants.MeasureReportSubmissionScheduler.Group,
                            $"{entity.Id}-{entity.ReportEndDate}",
                            cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to re-schedule Quartz job for report schedule {ReportScheduleId}", entity.Id.SanitizeForLog());
                        throw new InvalidOperationException($"Failed to re-schedule job for report schedule '{reportTrackingId}'.");
                    }
                }
                else
                {
                    _logger.LogWarning("Skipping Quartz job re-schedule for report schedule {ReportScheduleId}: ReportEndDate {ReportEndDate} is in the past", entity.Id.SanitizeForLog(), entity.ReportEndDate);
                }
            }

            // Tracked: SaveChanges writes only these columns, so a concurrent retention claim is kept.
            entity.IsDeleted = false;
            entity.ModifyDate = DateTime.UtcNow;
            entity.SoftDeletedDate = null;
            RequestStatusRefresh(entity.Id);
            await _context.SaveChangesAsync(cancellationToken);
        }

            public async Task<PagedConfigModel<ReportSummaryApiModel>> GetReportSummaries(
                string? facilityId,
                LifecycleReportStatus? status,
                string? sortBy,
                SortOrder? sortOrder,
                int pageSize,
                int pageNumber,
                CancellationToken cancellationToken = default)
        {
                var query = CreateReportSummaryQuery(_context.ReportSchedule);

                if (!string.IsNullOrWhiteSpace(facilityId))
                    query = query.Where(summary => summary.FacilityId == facilityId);

                if (status.HasValue)
                    query = query.Where(summary => summary.Status == status.Value);

                query = sortBy?.ToLower() switch
                {
                    "facilityid" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.FacilityId) : query.OrderBy(summary => summary.FacilityId),
                    "reportstartdate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.ReportStartDate) : query.OrderBy(summary => summary.ReportStartDate),
                    "reportenddate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.ReportEndDate) : query.OrderBy(summary => summary.ReportEndDate),
                    "reporttype" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.ReportTypes.FirstOrDefault()) : query.OrderBy(summary => summary.ReportTypes.FirstOrDefault()),
                    "status" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.Status) : query.OrderBy(summary => summary.Status),
                    "patientcount" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.PatientCount) : query.OrderBy(summary => summary.PatientCount),
                    "initialpopulationcount" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.InitialPopulationCount) : query.OrderBy(summary => summary.InitialPopulationCount),
                    "lastupdateddate" => sortOrder == SortOrder.Descending ? query.OrderByDescending(summary => summary.LastUpdatedDate) : query.OrderBy(summary => summary.LastUpdatedDate),
                    _ => query.OrderByDescending(summary => summary.LastUpdatedDate)
                };

                var totalCount = await query.CountAsync(cancellationToken);
                var results = await query
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .ToListAsync(cancellationToken);

                return new PagedConfigModel<ReportSummaryApiModel>(
                    results,
                    new PaginationMetadata(pageSize, pageNumber, totalCount));
        }

        public async Task<ReportSummaryApiModel?> GetReportSummary(
            string reportScheduleId,
            CancellationToken cancellationToken = default)
        {
            if (!Guid.TryParse(reportScheduleId, out var parsedReportScheduleId))
                return null;

            return await CreateReportSummaryQuery(
                    _context.ReportSchedule.Where(schedule => schedule.Id == parsedReportScheduleId))
                .FirstOrDefaultAsync(cancellationToken);
            }

            private static IQueryable<ReportSummaryApiModel> CreateReportSummaryQuery(IQueryable<ReportSchedule> schedules)
            {
                    return schedules
                        .Select(reportSchedule => new ReportSummaryApiModel
                    {
                            ReportScheduleId = reportSchedule.Id.ToString(),
                            FacilityId = reportSchedule.FacilityId,
                            ReportStartDate = reportSchedule.ReportStartDate,
                            ReportEndDate = reportSchedule.ReportEndDate,
                            ReportTypes = reportSchedule.ReportTypes.Select(reportType => reportType.ReportType).ToList(),
                            // The status the report reached, deleted or not. Canceled is stored when a report
                            // is aborted; it is not put in for every deleted report. IsDeleted says it is deleted.
                            Status = reportSchedule.ReportStatus,
                            IsDeleted = reportSchedule.IsDeleted == true,
                            PatientCount = reportSchedule.ReportEntries.Count(),
                            InitialPopulationCount = reportSchedule.ReportPopulations
                                .SelectMany(reportPopulation => reportPopulation.GroupPopulations)
                            .Where(groupPopulation => groupPopulation.PopulationId == "initial-population")
                            .SelectMany(groupPopulation => groupPopulation.MeasureReportPopulations)
                            .Count(),
                            LastUpdatedDate = reportSchedule.ModifyDate ?? reportSchedule.CreateDate
                    });
        }

        /// <summary>
        /// Records the first time a report reaches a terminal status. A regenerate or any later write
        /// never moves it. See dev-docs/report-retention-dates.md.
        /// </summary>
        private static void StampCompletedDate(ReportSchedule entity, DateTimeOffset now)
        {
            if (!entity.Status.IsTerminal() || entity.CompletedDate.HasValue)
            {
                return;
            }

            entity.CompletedDate = now;
        }

        /// <summary>
        /// Records when a report that had not finished was soft-deleted. A finished report ages from
        /// <see cref="ReportSchedule.CompletedDate"/> instead, so its delete leaves no date.
        /// </summary>
        private static void StampSoftDeletedDate(ReportSchedule entity, DateTimeOffset now)
        {
            if (entity.Status.IsTerminal())
            {
                return;
            }

            entity.SoftDeletedDate = now;
        }
    }
}

using LantanaGroup.Link.DMRP.Business.Managers;
using LantanaGroup.Link.DMRP.Models;
using LantanaGroup.Link.DMRP.Models.Exceptions;
using LantanaGroup.Link.DMRP.Scheduling;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.DMRP.Data.Entities;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;

namespace LantanaGroup.Link.DMRP.Business
{
    /// <summary>
    /// Adds NHSN measure enrollment to the host's facility operations. A facility's scheduled reports
    /// stop being something a caller supplies and become something derived from the facility's DMRP
    /// reporting plans, and a facility that is removed outright takes its reporting plans with it.
    /// </summary>
    /// <remarks>
    /// Every operation still runs the host's (tenant service) implementation. This type owns only the difference
    /// DMRP makes, so the host remains the single place facilities are validated, persisted and
    /// scheduled.
    /// </remarks>
    public sealed class DmrpFacilityOperations : IFacilityOperations
    {
        private readonly ILogger<DmrpFacilityOperations> _logger;
        private readonly IFacilityOperations _hostImplementation;
        private readonly IReportingPlanSource _reportingPlans;
        private readonly IReportingPlanScheduleProjector _scheduleProjector;
        private readonly IFacilityReportingPlanManager _reportingPlanManager;

        /// <summary>
        /// Held for its transaction control only. Facilities and reporting plans persist through the
        /// same context, so a transaction opened here covers the host's writes as well as this
        /// module's.
        /// </summary>
        private readonly IEntityRepository<FacilityReportingPlan> _reportingPlanRepository;

        private readonly IFacilityReportingPeriodResolver _facilityReportingPeriodResolver;
        private readonly IDmrpReportingPlanSync _sync;
        private readonly IDmrpNightlyJobReconciler _reconciler;

        public DmrpFacilityOperations(ILogger<DmrpFacilityOperations> logger,
            IFacilityOperations hostImplementation,
            IReportingPlanSource reportingPlans,
            IReportingPlanScheduleProjector scheduleProjector,
            IFacilityReportingPlanManager reportingPlanManager,
            IEntityRepository<FacilityReportingPlan> reportingPlanRepository,
            IFacilityReportingPeriodResolver facilityReportingPeriodResolver,
            IDmrpReportingPlanSync sync,
            IDmrpNightlyJobReconciler reconciler)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _hostImplementation = hostImplementation ?? throw new ArgumentNullException(nameof(hostImplementation));
            _reportingPlans = reportingPlans ?? throw new ArgumentNullException(nameof(reportingPlans));
            _scheduleProjector = scheduleProjector ?? throw new ArgumentNullException(nameof(scheduleProjector));
            _reportingPlanManager = reportingPlanManager ?? throw new ArgumentNullException(nameof(reportingPlanManager));
            _reportingPlanRepository = reportingPlanRepository ?? throw new ArgumentNullException(nameof(reportingPlanRepository));
            _facilityReportingPeriodResolver = facilityReportingPeriodResolver ?? throw new ArgumentNullException(nameof(facilityReportingPeriodResolver));
            _sync = sync ?? throw new ArgumentNullException(nameof(sync));
            _reconciler = reconciler ?? throw new ArgumentNullException(nameof(reconciler));
        }

        /// <summary>
        /// Creates the facility and the reporting plans it is created with as one unit.
        /// </summary>
        /// <remarks>
        /// The host owns duplicate-id and format validation and runs it inside its own
        /// <c>CreateAsync</c> - after the DMRP refresh below has already written rows. One
        /// transaction over both is what keeps a refused create from leaving them: a duplicate POST
        /// would otherwise re-sync a live facility's month, and a partial DMRP answer flips the rows
        /// it omits to <c>IsReporting = false</c>; a malformed POST would leave plan rows for a
        /// facility that never existed. Same pattern as <see cref="DeleteAsync"/>, for the same
        /// reason: both write through the host's context, so one transaction covers both.
        /// </remarks>
        public async Task CreateAsync(FacilityModel facility, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(facility);

            RejectCallerSuppliedSchedule(facility);

            await _reportingPlanRepository.StartTransactionAsync(cancellationToken);

            try
            {
                // A facility onboarded mid-month must not be dark until the next month end: ask DMRP
                // now. Fail closed - an admin who sees the 502 can retry; a facility silently created
                // with no plans would report nothing for weeks.
                if (!string.IsNullOrWhiteSpace(facility.FacilityId))
                {
                    var period = _facilityReportingPeriodResolver.Resolve(facility.FacilityId, facility.TimeZone);
                    await _sync.SyncAsync(facility, period.Month, period.Year, cancellationToken);
                }

                facility.ScheduledReports = await BuildScheduleAsync(facility, cancellationToken);

                await _hostImplementation.CreateAsync(facility, cancellationToken);

                await _reportingPlanRepository.CommitTransactionAsync(cancellationToken);
            }
            catch
            {
                await RollbackQuietlyAsync("creation", facility.FacilityId ?? string.Empty, cancellationToken);
                throw;
            }

            // After the commit: Quartz keeps its own store and cannot enlist, so there is nothing to
            // undo if this fails and nothing to gain from doing it while the transaction is open.
            await EnsureZoneJobAsync(facility, cancellationToken);
        }

        public async Task UpdateAsync(FacilityModel existingFacility, FacilityModel updatedFacility,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(existingFacility);
            ArgumentNullException.ThrowIfNull(updatedFacility);

            RejectCallerSuppliedSchedule(updatedFacility);

            var facilityId = updatedFacility.FacilityId ?? existingFacility.FacilityId ?? string.Empty;
            var orgIdChanged = !string.IsNullOrWhiteSpace(facilityId) &&
                               NhsnOrgIdResolver.Resolve(existingFacility.NhsnOrgId, facilityId) !=
                               NhsnOrgIdResolver.Resolve(updatedFacility.NhsnOrgId, facilityId);

            if (!orgIdChanged)
            {
                // The period is read from the timezone being saved, not the one on record, so a facility
                // that moves timezone in the same request is scheduled against the period it moved to.
                updatedFacility.ScheduledReports = await BuildScheduleAsync(updatedFacility, cancellationToken);

                await _hostImplementation.UpdateAsync(existingFacility, updatedFacility, cancellationToken);

                await EnsureZoneJobAsync(updatedFacility, cancellationToken);
                return;
            }

            // The plans on record were fetched under the old org id, so DMRP is asked again under the new
            // one before the schedule is derived. Same unit and fail-closed rule as CreateAsync.
            await _reportingPlanRepository.StartTransactionAsync(cancellationToken);

            try
            {
                var period = _facilityReportingPeriodResolver.Resolve(facilityId, updatedFacility.TimeZone);
                var syncTarget = new FacilityModel { FacilityId = facilityId, NhsnOrgId = updatedFacility.NhsnOrgId };
                await _sync.SyncAsync(syncTarget, period.Month, period.Year, cancellationToken);

                updatedFacility.ScheduledReports = await BuildScheduleAsync(updatedFacility, cancellationToken);

                await _hostImplementation.UpdateAsync(existingFacility, updatedFacility, cancellationToken);

                await _reportingPlanRepository.CommitTransactionAsync(cancellationToken);
            }
            catch
            {
                await RollbackQuietlyAsync("update", facilityId, cancellationToken);
                throw;
            }

            await EnsureZoneJobAsync(updatedFacility, cancellationToken);
        }

        /// <summary>
        /// Removes the facility and its reporting plans as one unit.
        /// </summary>
        /// <remarks>
        /// The order still matters - the host's delete can refuse, and plans removed ahead of a refused
        /// delete would leave a facility that reports nothing - but order alone is not enough. If the
        /// plan cleanup failed after the facility row was gone, the plans were stranded: nothing ever
        /// collected them, they blocked measure mapping deletes, and a facility later created with the
        /// same id silently inherited a previous incarnation's schedule.
        /// <para>
        /// Both live in the host's database context, so one transaction covers them. Quartz keeps its
        /// own store and cannot enlist, so a rollback leaves the restored facility without its jobs
        /// until the delete is retried or the service restarts - <c>ScheduleService.StartAsync</c>
        /// rebuilds jobs for every facility that is not deleted, and removing them is idempotent. That
        /// heals; a stranded reporting plan does not.
        /// </para>
        /// </remarks>
        public async Task DeleteAsync(string facilityId, CancellationToken cancellationToken = default)
        {
            await _reportingPlanRepository.StartTransactionAsync(cancellationToken);

            int removed;

            try
            {
                await _hostImplementation.DeleteAsync(facilityId, cancellationToken);

                removed = await _reportingPlanManager.DeleteForFacilityAsync(facilityId, cancellationToken);

                await _reportingPlanRepository.CommitTransactionAsync(cancellationToken);
            }
            catch
            {
                await RollbackQuietlyAsync("deletion", facilityId, cancellationToken);
                throw;
            }

            _logger.LogInformation("Deleted {Count} reporting plan(s) belonging to removed facility {FacilityId}",
                removed, facilityId.SanitizeForLog());
        }

        /// <summary>
        /// A rollback that fails must not replace the error that caused it, or the caller is told about
        /// the cleanup instead of the thing that actually went wrong.
        /// </summary>
        private async Task RollbackQuietlyAsync(string operation, string facilityId, CancellationToken cancellationToken)
        {
            try
            {
                await _reportingPlanRepository.RollbackTransactionAsync(cancellationToken);
            }
            catch (Exception rollbackFailure)
            {
                _logger.LogError(rollbackFailure,
                    "Rolling back the {Operation} of facility {FacilityId} failed. Its reporting plans may be left behind; clear them with DELETE api/dmrp/reporting-plans/facilities/{FacilityId}.",
                    operation, facilityId.SanitizeForLog(), facilityId.SanitizeForLog());
            }
        }

        /// <summary>
        /// Soft delete keeps the facility's reporting plans. The facility can be restored, and the
        /// plans are the record of what DMRP said it was enrolled to report while it was active.
        /// </summary>
        public Task SoftDeleteAsync(string facilityId, CancellationToken cancellationToken = default) =>
            _hostImplementation.SoftDeleteAsync(facilityId, cancellationToken);

        public async Task RestoreAsync(FacilityModel facility, CancellationToken cancellationToken = default)
        {
            await _hostImplementation.RestoreAsync(facility, cancellationToken);

            await EnsureZoneJobAsync(facility, cancellationToken);
        }

        /// <summary>
        /// The nightly job is per timezone, so a save only has to make sure the zone it names has
        /// one. Idempotent and cheap; enrollment changes never touch Quartz.
        /// </summary>
        /// <remarks>
        /// Every caller runs this after the facility is committed, so a Quartz failure here would
        /// turn a successful save into a 5xx for a facility that does exist - and a caller retrying
        /// cannot fix Quartz. It is logged and swallowed instead: the reconciler's
        /// <c>ReconcileAllAsync</c> rebuilds every zone's job at the next boot, so the cost is at
        /// most the nights between now and then, and only for a timezone no other facility uses.
        /// </remarks>
        private async Task EnsureZoneJobAsync(FacilityModel facility, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(facility.TimeZone))
            {
                return;
            }

            try
            {
                await _reconciler.EnsureZoneJobAsync(facility.TimeZone, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Facility {FacilityId} was saved, but its DMRP nightly job for timezone {TimeZone} could not be scheduled. The next start-up reconcile will create it.",
                    (facility.FacilityId ?? string.Empty).SanitizeForLog(), facility.TimeZone.SanitizeForLog());
            }
        }

        /// <summary>
        /// Turns the facility's enrolled measures into the schedule the host stores, grouping the dQMs
        /// by the frequency their measure mapping carries.
        /// </summary>
        private async Task<TenantScheduledReportConfig> BuildScheduleAsync(FacilityModel facility,
            CancellationToken cancellationToken)
        {
            var facilityId = facility.FacilityId;

            if (string.IsNullOrWhiteSpace(facilityId))
            {
                // The host rejects this on its own with a message naming the field. Returning an empty
                // schedule lets that happen instead of failing here on a lookup that cannot succeed.
                return EmptySchedule();
            }

            var reportingPeriod = _facilityReportingPeriodResolver.Resolve(facilityId, facility.TimeZone);

            var entries = await _reportingPlans.GetForPeriodAsync(facilityId, reportingPeriod.Month, reportingPeriod.Year, cancellationToken);

            if (entries.Count == 0)
            {
                _logger.LogInformation(
                    "Facility {FacilityId} has no reporting plans for {Month}/{Year}; it is scheduled for no reports.",
                    facilityId.SanitizeForLog(), reportingPeriod.Month, reportingPeriod.Year);

                return EmptySchedule();
            }

            // The same derivation the facility-facing look-ahead runs. Shared rather than repeated:
            // a facility told it will report something Link is not going to run is worse than a
            // facility told nothing.
            return _scheduleProjector.Project(entries, facilityId, reportingPeriod);
        }

        /// <summary>
        /// The remedy the message names has to be one the caller can actually carry out. Leaving
        /// scheduledReports out of the request body is not: its three arrays are non-nullable, so model
        /// binding rejects an absent block before this ever runs. An empty block is what gets through.
        /// </summary>
        private static void RejectCallerSuppliedSchedule(FacilityModel facility)
        {
            if (!HasScheduledReports(facility.ScheduledReports))
            {
                return;
            }

            throw new ScheduledReportsNotAcceptedException(
                "Scheduled reports cannot be set on a facility while DMRP is enabled. They are derived from the facility's DMRP reporting plans. Resubmit with empty daily, weekly and monthly arrays in scheduledReports.");
        }

        private static bool HasScheduledReports(TenantScheduledReportConfig? schedule) =>
            schedule is not null
            && ((schedule.Daily?.Length ?? 0) > 0
                || (schedule.Weekly?.Length ?? 0) > 0
                || (schedule.Monthly?.Length ?? 0) > 0);

        private static TenantScheduledReportConfig EmptySchedule() =>
            ReportingPlanScheduleProjector.EmptySchedule();
    }
}

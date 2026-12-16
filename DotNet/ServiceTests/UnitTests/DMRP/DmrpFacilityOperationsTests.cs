using FluentAssertions;
using LantanaGroup.Link.DMRP.Api;
using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.DMRP.Business.Managers;
using LantanaGroup.Link.DMRP.Models.Exceptions;
using LantanaGroup.Link.DMRP.Scheduling;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Quartz;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DMRP
{
    /// <summary>
    /// With DMRP enabled, a facility's scheduled reports stop being something a caller supplies and
    /// become something derived from its reporting plans. These cover that substitution and the
    /// clean-up that follows a facility being removed.
    /// </summary>
    [Trait("Category", "UnitTests")]
    public class DmrpFacilityOperationsTests
    {
        private const string FacilityId = "100";

        /// <summary>
        /// Fixed so the period the source is asked for is predictable. June in UTC is still May in
        /// Chicago at this instant, which is what the timezone test turns on.
        /// </summary>
        private static readonly DateTimeOffset FixedNow = new(2026, 6, 1, 2, 30, 0, TimeSpan.Zero);

        private readonly Mock<IFacilityOperations> _inner = new();
        private readonly Mock<IReportingPlanSource> _plans = new();
        private readonly Mock<IFacilityReportingPlanManager> _planManager = new();
        private Action? _onBegin;
        private Action? _onCommit;
        private Action? _onRollback;
        private static readonly DmrpReportingPlanSnapshot Snapshot = new(FacilityId, FixedNow.Month, FixedNow.Year, []);

        private async Task ExecuteInTransaction(Func<CancellationToken, Task> operation, CancellationToken token)
        {
            _onBegin?.Invoke();
            try
            {
                await operation(token);
                _onCommit?.Invoke();
            }
            catch
            {
                _onRollback?.Invoke();
                throw;
            }
        }
        private readonly Mock<IFacilityTimeZoneSource> _timeZoneSource = new();
        private readonly Mock<IDmrpReportingPlanSync> _sync = new();
        private readonly Mock<IDmrpNightlyJobReconciler> _reconciler = new();

        private DmrpFacilityOperations CreateOperations(
            Func<Func<CancellationToken, Task>, CancellationToken, Task>? transaction = null) =>
            // The real projector and period resolver rather than mocks: these tests assert on the
            // schedule that comes out and the period it was read for, and both derivations are
            // exactly what moved behind their seams.
            new(NullLogger<DmrpFacilityOperations>.Instance, _inner.Object, _plans.Object,
                new ReportingPlanScheduleProjector(NullLogger<ReportingPlanScheduleProjector>.Instance),
                _planManager.Object, transaction ?? ExecuteInTransaction,
                new FacilityReportingPeriodResolver(NullLogger<FacilityReportingPeriodResolver>.Instance,
                    new FixedTimeProvider(FixedNow), _timeZoneSource.Object),
                _sync.Object, _reconciler.Object);

        private void GivenPlan(params ReportingPlanEntry[] entries) =>
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(entries);

        [Theory]
        [InlineData("create")]
        [InlineData("update")]
        [InlineData("delete")]
        public async Task Transient_database_failure_replays_database_work_without_repeating_external_calls(string operation)
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder()
                .UseSqlite(connection, sql => sql.ExecutionStrategy(dependencies =>
                    new SqlServerRetryingExecutionStrategy(dependencies)))
                .Options;
            await using var context = new DbContext(options);
            var operations = CreateOperations(context.ExecuteInTransactionAsync);
            var existing = Facility();
            var updated = Facility();
            updated.NhsnOrgId = "12345";
            GivenPlan();
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => Assert.Null(context.Database.CurrentTransaction))
                .ReturnsAsync(Snapshot);
            _sync.Setup(s => s.ApplyAsync(Snapshot, It.IsAny<CancellationToken>()))
                .Callback(() => Assert.NotNull(context.Database.CurrentTransaction))
                .ReturnsAsync(DmrpSyncResult.Nothing);
            _reconciler.Setup(r => r.EnsureZoneJobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => Assert.Null(context.Database.CurrentTransaction))
                .Returns(Task.CompletedTask);

            var timeout = new TimeoutException("Transient database failure");
            switch (operation)
            {
                case "create":
                    _inner.SetupSequence(i => i.CreateAsync(updated, It.IsAny<CancellationToken>()))
                        .ThrowsAsync(timeout).Returns(Task.CompletedTask);
                    await operations.CreateAsync(updated);
                    _inner.Verify(i => i.CreateAsync(updated, It.IsAny<CancellationToken>()), Times.Exactly(2));
                    break;
                case "update":
                    _inner.SetupSequence(i => i.UpdateAsync(existing, updated, It.IsAny<CancellationToken>()))
                        .ThrowsAsync(timeout).Returns(Task.CompletedTask);
                    await operations.UpdateAsync(existing, updated);
                    _inner.Verify(i => i.UpdateAsync(existing, updated, It.IsAny<CancellationToken>()), Times.Exactly(2));
                    break;
                case "delete":
                    _planManager.SetupSequence(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()))
                        .ThrowsAsync(timeout).ReturnsAsync(1);
                    await operations.DeleteAsync(FacilityId);
                    _inner.Verify(i => i.DeleteAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Exactly(2));
                    _planManager.Verify(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Exactly(2));
                    break;
            }

            var refreshes = operation == "delete" ? 0 : 1;
            _sync.Verify(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<CancellationToken>()), Times.Exactly(refreshes));
            _sync.Verify(s => s.ApplyAsync(Snapshot, It.IsAny<CancellationToken>()), Times.Exactly(refreshes * 2));
            _reconciler.Verify(r => r.EnsureZoneJobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Exactly(refreshes));
        }

        [Fact]
        public async Task Delete_reuses_the_prepared_delete_and_leaves_replacement_plans_intact()
        {
            var preparation = _inner.As<IFacilityDeletePreparation>();
            var preparedAttempts = 0;
            var replacement = new ApplicationException("The facility identity changed.");
            preparation.Setup(p => p.PrepareDeleteAsync(FacilityId, It.IsAny<CancellationToken>()))
                .ReturnsAsync((CancellationToken _) =>
                    ++preparedAttempts == 1 ? Task.CompletedTask : Task.FromException(replacement));
            _planManager.Setup(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TimeoutException("Transient cleanup failure."));
            var operations = CreateOperations(async (operation, token) =>
            {
                await Assert.ThrowsAsync<TimeoutException>(() => operation(token));
                await operation(token);
            });

            Assert.Same(replacement, await Assert.ThrowsAsync<ApplicationException>(() => operations.DeleteAsync(FacilityId)));
            preparation.Verify(p => p.PrepareDeleteAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
            _planManager.Verify(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        }

        private static FacilityModel Facility(TenantScheduledReportConfig? scheduledReports = null,
            string timeZone = "UTC") => new()
            {
                FacilityId = FacilityId,
                FacilityName = "Test Facility",
                TimeZone = timeZone,
                ScheduledReports = scheduledReports ?? new TenantScheduledReportConfig()
            };

        private static TenantScheduledReportConfig Schedule(string[]? daily = null, string[]? weekly = null,
            string[]? monthly = null) => new()
            {
                Daily = daily ?? Array.Empty<string>(),
                Weekly = weekly ?? Array.Empty<string>(),
                Monthly = monthly ?? Array.Empty<string>()
            };

        [Fact]
        public async Task Create_derives_the_schedule_from_the_facilitys_reporting_plans()
        {
            GivenPlan(
                new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly),
                new ReportingPlanEntry("HTCDI", "dqm-daily", Frequency.Daily));

            var facility = Facility();

            await CreateOperations().CreateAsync(facility);

            _inner.Verify(i => i.CreateAsync(facility, It.IsAny<CancellationToken>()), Times.Once);

            Assert.Equal(new[] { "dqm-daily" }, facility.ScheduledReports.Daily);
            Assert.Equal(new[] { "dqm-monthly" }, facility.ScheduledReports.Monthly);
            Assert.Empty(facility.ScheduledReports.Weekly);
        }

        [Fact]
        public async Task Update_derives_the_schedule_from_the_facilitys_reporting_plans()
        {
            GivenPlan(new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly));

            var existing = Facility(Schedule(monthly: new[] { "dqm-was-here" }));
            var updated = Facility();

            await CreateOperations().UpdateAsync(existing, updated);

            _inner.Verify(i => i.UpdateAsync(existing, updated, It.IsAny<CancellationToken>()), Times.Once);

            Assert.Equal(new[] { "dqm-monthly" }, updated.ScheduledReports.Monthly);
        }

        /// <summary>
        /// Two NHSN measures can map to the same dQM, and the host refuses a schedule that names one
        /// twice.
        /// </summary>
        [Fact]
        public async Task Names_a_dqm_once_when_two_measures_map_to_it()
        {
            GivenPlan(
                new ReportingPlanEntry("HOB", "ach-monthly", Frequency.Monthly),
                new ReportingPlanEntry("HTCDI", "ach-monthly", Frequency.Monthly));

            var facility = Facility();

            await CreateOperations().CreateAsync(facility);

            Assert.Equal(new[] { "ach-monthly" }, facility.ScheduledReports.Monthly);
        }

        /// <summary>
        /// The unmapped entry carries a frequency the schedule does have a bucket for, so the only
        /// thing that can exclude it is the missing dQM.
        /// </summary>
        [Fact]
        public async Task Excludes_an_enrolled_measure_that_has_no_dqm_mapped()
        {
            GivenPlan(
                new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly),
                new ReportingPlanEntry("NEWMEASURE", string.Empty, Frequency.Monthly));

            var facility = Facility();

            await CreateOperations().CreateAsync(facility);

            Assert.Equal(new[] { "dqm-monthly" }, facility.ScheduledReports.Monthly);
            Assert.Empty(facility.ScheduledReports.Daily);
            Assert.Empty(facility.ScheduledReports.Weekly);
        }

        /// <summary>
        /// The schedule the host stores has a bucket for daily, weekly and monthly and nothing else, so
        /// a measure mapped as adhoc belongs to no bucket rather than to a default one.
        /// </summary>
        [Fact]
        public async Task Excludes_an_enrolled_measure_mapped_to_an_adhoc_frequency()
        {
            GivenPlan(
                new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly),
                new ReportingPlanEntry("HTCDI", "dqm-adhoc", Frequency.Adhoc));

            var facility = Facility();

            await CreateOperations().CreateAsync(facility);

            Assert.Equal(new[] { "dqm-monthly" }, facility.ScheduledReports.Monthly);
            Assert.Empty(facility.ScheduledReports.Daily);
            Assert.Empty(facility.ScheduledReports.Weekly);
        }

        /// <summary>
        /// A facility enrolled in nothing is scheduled for nothing. The three arrays must still be
        /// present: the host reads them without a null check.
        /// </summary>
        [Fact]
        public async Task Schedules_no_reports_for_a_facility_with_no_reporting_plans()
        {
            GivenPlan();

            var facility = Facility();

            await CreateOperations().CreateAsync(facility);

            Assert.Empty(facility.ScheduledReports.Daily);
            Assert.Empty(facility.ScheduledReports.Weekly);
            Assert.Empty(facility.ScheduledReports.Monthly);
        }

        [Fact]
        public async Task Reads_the_reporting_period_in_the_facilitys_own_timezone()
        {
            GivenPlan();

            // FixedNow is 1 June 02:30 UTC, which is 31 May in Chicago.
            await CreateOperations().CreateAsync(Facility(timeZone: "America/Chicago"));

            _plans.Verify(p => p.GetForPeriodAsync(FacilityId, 5, 2026, It.IsAny<CancellationToken>()), Times.Once);
        }

        /// <summary>
        /// The host validates the timezone and answers with a message naming it, so an unusable one has
        /// to reach the host rather than failing here first.
        /// </summary>
        [Fact]
        public async Task Falls_back_to_utc_when_the_facilitys_timezone_is_unusable()
        {
            GivenPlan();

            await CreateOperations().CreateAsync(Facility(timeZone: "Not/AZone"));

            _plans.Verify(p => p.GetForPeriodAsync(FacilityId, 6, 2026, It.IsAny<CancellationToken>()), Times.Once);
            _inner.Verify(i => i.CreateAsync(It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        /// <summary>
        /// A facility that moves timezone in the same save is scheduled against the period of the zone
        /// it is moving to, not the one on record.
        /// </summary>
        [Fact]
        public async Task Update_reads_the_period_in_the_timezone_being_saved()
        {
            GivenPlan();

            // FixedNow is 1 June 02:30 UTC: still June on record in UTC, already back in May in Chicago.
            await CreateOperations().UpdateAsync(Facility(timeZone: "UTC"), Facility(timeZone: "America/Chicago"));

            _plans.Verify(p => p.GetForPeriodAsync(FacilityId, 5, 2026, It.IsAny<CancellationToken>()), Times.Once);
        }

        /// <summary>
        /// The write path already holds the timezone being saved, so it never asks the host for the
        /// stored one - which, on a create, does not exist yet.
        /// </summary>
        [Fact]
        public async Task Never_asks_the_host_for_the_facilitys_timezone()
        {
            GivenPlan();

            await CreateOperations().CreateAsync(Facility(timeZone: "America/Chicago"));
            await CreateOperations().UpdateAsync(Facility(timeZone: "UTC"), Facility(timeZone: "America/Chicago"));

            _timeZoneSource.VerifyNoOtherCalls();
        }

        [Theory]
        [InlineData("daily")]
        [InlineData("weekly")]
        [InlineData("monthly")]
        public async Task Create_refuses_a_caller_supplied_schedule(string frequency)
        {
            var schedule = frequency switch
            {
                "daily" => Schedule(daily: new[] { "dqm" }),
                "weekly" => Schedule(weekly: new[] { "dqm" }),
                _ => Schedule(monthly: new[] { "dqm" })
            };

            var operations = CreateOperations();

            await Assert.ThrowsAsync<ScheduledReportsNotAcceptedException>(
                () => operations.CreateAsync(Facility(schedule)));

            _inner.Verify(i => i.CreateAsync(It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        /// <summary>
        /// An empty block is the only way a caller can decline to set a schedule: the three arrays are
        /// non-nullable, so model binding rejects a request that leaves scheduledReports out entirely.
        /// It must therefore pass rather than be treated as a caller-supplied schedule.
        /// </summary>
        [Fact]
        public async Task Accepts_an_explicitly_empty_schedule()
        {
            GivenPlan(new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly));

            var facility = Facility(Schedule());

            await CreateOperations().CreateAsync(facility);

            _inner.Verify(i => i.CreateAsync(facility, It.IsAny<CancellationToken>()), Times.Once);
            Assert.Equal(new[] { "dqm-monthly" }, facility.ScheduledReports.Monthly);
        }

        /// <summary>
        /// The message has to name a remedy the caller can carry out, which "resubmit without
        /// scheduledReports" is not.
        /// </summary>
        [Fact]
        public async Task Refusal_tells_the_caller_to_send_empty_arrays()
        {
            var operations = CreateOperations();

            var ex = await Assert.ThrowsAsync<ScheduledReportsNotAcceptedException>(
                () => operations.CreateAsync(Facility(Schedule(monthly: new[] { "dqm" }))));

            Assert.Contains("empty", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("without scheduledReports", ex.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public async Task Update_refuses_a_caller_supplied_schedule()
        {
            var operations = CreateOperations();

            await Assert.ThrowsAsync<ScheduledReportsNotAcceptedException>(
                () => operations.UpdateAsync(Facility(), Facility(Schedule(monthly: new[] { "dqm" }))));

            _inner.Verify(
                i => i.UpdateAsync(It.IsAny<FacilityModel>(), It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        /// <summary>
        /// The schedule already on the facility being replaced is not the caller's input, so it must
        /// not be treated as one.
        /// </summary>
        [Fact]
        public async Task Update_ignores_the_schedule_on_the_facility_being_replaced()
        {
            GivenPlan(new ReportingPlanEntry("HOB", "dqm-monthly", Frequency.Monthly));

            await CreateOperations().UpdateAsync(Facility(Schedule(monthly: new[] { "dqm-was-here" })), Facility());

            _inner.Verify(
                i => i.UpdateAsync(It.IsAny<FacilityModel>(), It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()),
                Times.Once);
        }

        [Fact]
        public async Task Delete_removes_the_facility_before_its_reporting_plans()
        {
            var sequence = new List<string>();

            _onBegin = () => sequence.Add("begin");

            _inner.Setup(i => i.DeleteAsync(FacilityId, It.IsAny<CancellationToken>()))
                .Callback(() => sequence.Add("facility"))
                .Returns(Task.CompletedTask);

            _planManager.Setup(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()))
                .Callback(() => sequence.Add("plans"))
                .ReturnsAsync(2);

            _onCommit = () => sequence.Add("commit");

            await CreateOperations().DeleteAsync(FacilityId);

            Assert.Equal(new[] { "begin", "facility", "plans", "commit" }, sequence);
        }

        /// <summary>
        /// Both deletes are one unit. Without the rollback, a failure here left the facility gone and
        /// its plans behind - nothing collected them, they blocked measure mapping deletes, and a
        /// facility later created with the same id inherited them.
        /// </summary>
        [Fact]
        public async Task Delete_rolls_back_the_facility_when_the_plan_cleanup_fails()
        {
            _planManager.Setup(m => m.DeleteForFacilityAsync(FacilityId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("plan cleanup failed"));

            var rolledBack = false;
            var committed = false;
            _onRollback = () => rolledBack = true;
            _onCommit = () => committed = true;
            var operations = CreateOperations();

            await Assert.ThrowsAsync<InvalidOperationException>(() => operations.DeleteAsync(FacilityId));

            Assert.True(rolledBack);
            Assert.False(committed);
        }

        [Fact]
        public async Task Delete_surfaces_the_original_failure()
        {
            _inner.Setup(i => i.DeleteAsync(FacilityId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ApplicationException("facility delete refused"));

            var operations = CreateOperations();

            var thrown = await Assert.ThrowsAsync<ApplicationException>(() => operations.DeleteAsync(FacilityId));

            Assert.Equal("facility delete refused", thrown.Message);
        }

        /// <summary>
        /// Plans deleted ahead of a delete the host refuses would leave a facility that reports nothing.
        /// </summary>
        [Fact]
        public async Task Delete_keeps_the_reporting_plans_when_the_facility_delete_fails()
        {
            _inner.Setup(i => i.DeleteAsync(FacilityId, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new ApplicationException("nope"));

            var operations = CreateOperations();

            await Assert.ThrowsAsync<ApplicationException>(() => operations.DeleteAsync(FacilityId));

            _planManager.Verify(m => m.DeleteForFacilityAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        /// <summary>
        /// A soft-deleted facility can be restored, and its plans are the record of what it was enrolled
        /// to report while it was active.
        /// </summary>
        [Fact]
        public async Task Soft_delete_keeps_the_reporting_plans()
        {
            await CreateOperations().SoftDeleteAsync(FacilityId);

            _inner.Verify(i => i.SoftDeleteAsync(FacilityId, It.IsAny<CancellationToken>()), Times.Once);
            _planManager.Verify(m => m.DeleteForFacilityAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }

        [Fact]
        public async Task Restore_only_restores_the_facility()
        {
            var facility = Facility();

            await CreateOperations().RestoreAsync(facility);

            _inner.Verify(i => i.RestoreAsync(facility, It.IsAny<CancellationToken>()), Times.Once);
            _plans.VerifyNoOtherCalls();
            _planManager.VerifyNoOtherCalls();
        }

        [Fact]
        public async Task Create_refreshes_the_current_month_from_dmrp_before_deriving_the_schedule()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var order = new List<string>();
            _sync.Setup(s => s.FetchAsync(It.Is<FacilityModel>(f => f.FacilityId == "100"), FixedNow.Month, FixedNow.Year, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("sync")).ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync("100", FixedNow.Month, FixedNow.Year, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("read")).ReturnsAsync(Array.Empty<ReportingPlanEntry>());

            await CreateOperations().CreateAsync(facility);

            order.Should().Equal("sync", "read");
        }

        [Fact]
        public async Task Update_that_changes_the_org_id_syncs_under_the_new_one_before_deriving_the_schedule()
        {
            var existing = new FacilityModel { Id = Guid.NewGuid(), FacilityId = "17150-hfhs", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var updated = new FacilityModel { FacilityId = "17150-hfhs", NhsnOrgId = "17150", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var order = new List<string>();
            _sync.Setup(s => s.FetchAsync(It.Is<FacilityModel>(f => f.NhsnOrgId == "17150"), FixedNow.Month, FixedNow.Year, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("sync")).ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync("17150-hfhs", FixedNow.Month, FixedNow.Year, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("read")).ReturnsAsync(Array.Empty<ReportingPlanEntry>());
            _inner.Setup(i => i.UpdateAsync(existing, updated, It.IsAny<CancellationToken>()))
                .Callback(() => order.Add("save")).Returns(Task.CompletedTask);

            await CreateOperations().UpdateAsync(existing, updated);

            order.Should().Equal("sync", "read", "save");
        }

        [Fact]
        public async Task Update_that_keeps_the_org_id_does_not_ask_dmrp()
        {
            var existing = new FacilityModel { Id = Guid.NewGuid(), FacilityId = "17150-hfhs", NhsnOrgId = "17150", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var updated = new FacilityModel { FacilityId = "17150-hfhs", NhsnOrgId = "17150", FacilityName = "Renamed", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());

            await CreateOperations().UpdateAsync(existing, updated);

            _sync.VerifyNoOtherCalls();
            _inner.Verify(i => i.UpdateAsync(existing, updated, It.IsAny<CancellationToken>()), Times.Once);
        }

        [Fact]
        public async Task Update_that_changes_the_org_id_fails_closed_when_dmrp_cannot_be_read()
        {
            var existing = new FacilityModel { Id = Guid.NewGuid(), FacilityId = "17150-hfhs", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var updated = new FacilityModel { FacilityId = "17150-hfhs", NhsnOrgId = "17150", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new DmrpApiException("down"));

            var operations = CreateOperations();
            var act = () => operations.UpdateAsync(existing, updated);

            await act.Should().ThrowAsync<DmrpApiException>();
            _inner.Verify(i => i.UpdateAsync(It.IsAny<FacilityModel>(), It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Create_syncs_with_the_org_id_being_created()
        {
            var facility = new FacilityModel
            {
                FacilityId = "17150-hfhs",
                NhsnOrgId = "17150",
                TimeZone = "UTC",
                ScheduledReports = EmptySchedule()
            };
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());

            await CreateOperations().CreateAsync(facility);

            // The facility isn't stored yet, so only the model being created can say what its org id is.
            _sync.Verify(s => s.FetchAsync(It.Is<FacilityModel>(f => f.NhsnOrgId == "17150"), It.IsAny<int>(),
                It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
            _sync.Verify(s => s.SyncAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Create_fails_closed_when_dmrp_cannot_be_read()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            _sync.Setup(s => s.FetchAsync(It.Is<FacilityModel>(f => f.FacilityId == "100"), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new DmrpApiException("down"));

            var operations = CreateOperations();
            var act = () => operations.CreateAsync(facility);

            await act.Should().ThrowAsync<DmrpApiException>();
            _inner.Verify(i => i.CreateAsync(It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        [Fact]
        public async Task Create_update_and_restore_ensure_the_zone_job_after_the_host_write()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "America/Chicago", ScheduledReports = EmptySchedule() };
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());

            var operations = CreateOperations();
            await operations.CreateAsync(facility);
            await operations.UpdateAsync(facility, facility);
            await operations.RestoreAsync(facility);

            _reconciler.Verify(r => r.EnsureZoneJobAsync("America/Chicago", It.IsAny<CancellationToken>()), Times.Exactly(3));
        }

        /// <summary>
        /// A facility with no timezone has no zone job to ensure. The host rejects it on its own;
        /// asking the reconciler for a job keyed on an empty string would only add a second failure.
        /// </summary>
        [Fact]
        public async Task A_facility_with_no_timezone_never_asks_for_a_zone_job()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "", ScheduledReports = EmptySchedule() };
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());

            var operations = CreateOperations();
            await operations.CreateAsync(facility);
            await operations.UpdateAsync(facility, facility);
            await operations.RestoreAsync(facility);

            _reconciler.VerifyNoOtherCalls();
        }

        /// <summary>
        /// The facility row is already committed by the time the zone job is ensured. A Quartz failure
        /// there would otherwise turn a 201 into a 500 for a facility that does exist, and the caller
        /// retrying cannot fix Quartz - the next boot's ReconcileAllAsync can.
        /// </summary>
        [Fact]
        public async Task A_reconciler_failure_after_the_facility_is_saved_does_not_fail_the_save()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "America/Chicago", ScheduledReports = EmptySchedule() };
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());
            _reconciler.Setup(r => r.EnsureZoneJobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new SchedulerException("quartz is down"));

            var operations = CreateOperations();
            var act = () => operations.CreateAsync(facility);

            await act.Should().NotThrowAsync();
            _inner.Verify(i => i.CreateAsync(facility, It.IsAny<CancellationToken>()), Times.Once);

        }

        /// <summary>
        /// The host owns duplicate-id and format validation, and it runs inside its own CreateAsync -
        /// after this class has already re-synced the facility's month from DMRP. Without one
        /// transaction over both, a duplicate POST re-synced a live facility (a partial DMRP answer
        /// flips absent rows to IsReporting=false) and a malformed one left plan rows for a facility
        /// that never existed.
        /// </summary>
        [Fact]
        public async Task Create_rolls_back_the_sync_when_the_host_refuses_the_facility()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "UTC", ScheduledReports = EmptySchedule() };
            var sequence = new List<string>();

            _onBegin = () => sequence.Add("begin");
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .Callback(() => sequence.Add("sync")).ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());
            _inner.Setup(i => i.CreateAsync(It.IsAny<FacilityModel>(), It.IsAny<CancellationToken>()))
                .Callback(() => sequence.Add("facility"))
                .ThrowsAsync(new ApplicationException("facility 100 already exists"));

            var rolledBack = false;
            var committed = false;
            _onRollback = () => rolledBack = true;
            _onCommit = () => committed = true;
            var operations = CreateOperations();

            await Assert.ThrowsAsync<ApplicationException>(() => operations.CreateAsync(facility));

            sequence.Should().Equal("sync", "begin", "facility");
            Assert.True(rolledBack);
            Assert.False(committed);
            _reconciler.VerifyNoOtherCalls();
        }

        /// <summary>The zone job is ensured only once the facility and its plans are committed.</summary>
        [Fact]
        public async Task Create_commits_before_it_ensures_the_zone_job()
        {
            var facility = new FacilityModel { FacilityId = "100", TimeZone = "America/Chicago", ScheduledReports = EmptySchedule() };
            var sequence = new List<string>();

            _onCommit = () => sequence.Add("commit");
            _sync.Setup(s => s.FetchAsync(It.IsAny<FacilityModel>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Snapshot);
            _plans.Setup(p => p.GetForPeriodAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(Array.Empty<ReportingPlanEntry>());
            _reconciler.Setup(r => r.EnsureZoneJobAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() => sequence.Add("zone job")).Returns(Task.CompletedTask);

            await CreateOperations().CreateAsync(facility);

            sequence.Should().Equal("commit", "zone job");
        }

        private static TenantScheduledReportConfig EmptySchedule() =>
            new() { Daily = Array.Empty<string>(), Weekly = Array.Empty<string>(), Monthly = Array.Empty<string>() };

        [Fact]
        public void Constructor_refuses_a_missing_period_resolver()
        {
            var exception = Assert.Throws<ArgumentNullException>(() =>
                new DmrpFacilityOperations(NullLogger<DmrpFacilityOperations>.Instance, _inner.Object, _plans.Object,
                    new ReportingPlanScheduleProjector(NullLogger<ReportingPlanScheduleProjector>.Instance),
                    _planManager.Object, ExecuteInTransaction, null!, _sync.Object, _reconciler.Object));

            Assert.Equal("facilityReportingPeriodResolver", exception.ParamName);
        }

        private sealed class FixedTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _utcNow;

            public FixedTimeProvider(DateTimeOffset utcNow) => _utcNow = utcNow;

            public override DateTimeOffset GetUtcNow() => _utcNow;
        }
    }
}

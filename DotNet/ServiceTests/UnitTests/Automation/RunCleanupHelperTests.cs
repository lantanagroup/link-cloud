using FluentAssertions;
using LantanaGroup.Automation;
using LantanaGroup.Automation.Helpers;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Automation.Link.Models;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Automation;

[Trait("Category", "UnitTests")]
public class RunCleanupHelperTests
{
    private static readonly TimeSpan QuiesceGrace = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TeardownRetention = TimeSpan.FromDays(14);

    [Fact]
    public void Guid_facility_with_no_automation_run_is_not_selected()
    {
        var facilityId = Guid.NewGuid().ToString();
        var facilities = Facilities(facilityId);

        SelectQuiesce(facilities, []).Should().BeEmpty();
        SelectTeardown(facilities, []).Should().BeEmpty();
    }

    [Fact]
    public void Qa_guid_tenant_without_an_automation_run_is_not_selected()
    {
        var qaFacility = "bf47f291-f206-4716-bd89-41cc1fa649e7";
        SelectQuiesce(Facilities(qaFacility), []).Should().BeEmpty();
        SelectTeardown(Facilities(qaFacility), []).Should().BeEmpty();
    }

    [Fact]
    public void Named_facility_is_never_treated_as_automation_leftover()
    {
        var leftovers = SelectQuiesce(
            Facilities("echs", "demo-hospital"),
            runs: []);

        leftovers.Should().BeEmpty();
    }

    [Theory]
    [InlineData(AutomationRunStatus.Queued)]
    [InlineData(AutomationRunStatus.Running)]
    [InlineData(AutomationRunStatus.LiveWindowOpen)]
    [InlineData(AutomationRunStatus.ReportFinalization)]
    public void Active_run_facility_is_protected(AutomationRunStatus status)
    {
        var runId = Guid.NewGuid();
        var facilityId = Guid.NewGuid().ToString();

        var leftovers = SelectQuiesce(
            Facilities(runId.ToString(), facilityId, Guid.NewGuid().ToString()),
            [Run(runId, facilityId, status, finishedAt: null)],
            now: DateTimeOffset.Parse("2026-08-28T20:00:00Z"));

        leftovers.Should().BeEmpty();
    }

    [Fact]
    public void Recently_finished_run_is_not_quiesced_within_grace()
    {
        var runId = Guid.NewGuid();
        var facilityId = runId.ToString();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");

        SelectQuiesce(
            Facilities(facilityId),
            [Run(runId, facilityId, AutomationRunStatus.Succeeded, finishedAt: now.AddMinutes(-1))],
            now).Should().BeEmpty();
    }

    [Fact]
    public void Finished_run_after_grace_is_quiesced_but_not_torn_down()
    {
        var runId = Guid.NewGuid();
        var facilityId = runId.ToString();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var runs = new[] { Run(runId, facilityId, AutomationRunStatus.Failed, finishedAt: now.AddHours(-2)) };

        SelectQuiesce(Facilities(facilityId), runs, now).Should().Equal(facilityId);
        SelectTeardown(Facilities(facilityId), runs, now).Should().BeEmpty();
    }

    [Fact]
    public void Finished_run_after_teardown_retention_is_torn_down()
    {
        var runId = Guid.NewGuid();
        var facilityId = runId.ToString();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");

        SelectTeardown(
            Facilities(facilityId),
            [Run(runId, facilityId, AutomationRunStatus.Cancelled, finishedAt: now.AddDays(-15))],
            now).Should().Equal(facilityId);
    }

    [Fact]
    public void Stale_active_guid_run_is_selected_after_retention()
    {
        var runId = Guid.NewGuid();
        var facilityId = Guid.NewGuid().ToString();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var stale = Run(runId, facilityId, AutomationRunStatus.Running, finishedAt: null);
        stale.AutomationCreatedFacility = true;
        stale.CreatedAt = now.AddDays(-15);
        stale.StartedAt = now.AddDays(-15);
        var runs = new[] { stale };

        RunCleanupHelper.SelectStaleActiveAutomationFacilities(
            Facilities(facilityId),
            runs,
            now,
            TeardownRetention).Should().Equal(facilityId);
    }

    [Fact]
    public void Stale_active_reused_guid_tenant_is_not_selected()
    {
        var runId = Guid.NewGuid();
        var tenantId = Guid.NewGuid().ToString();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var stale = Run(runId, tenantId, AutomationRunStatus.Running, finishedAt: null);
        stale.CreatedAt = now.AddDays(-15);
        stale.StartedAt = now.AddDays(-15);

        RunCleanupHelper.SelectStaleActiveAutomationFacilities(
            Facilities(tenantId),
            [stale],
            now,
            TeardownRetention).Should().BeEmpty();
    }

    [Fact]
    public void Stale_creator_does_not_select_a_facility_a_newer_run_still_uses()
    {
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var shared = Guid.NewGuid().ToString();
        var stale = Run(Guid.NewGuid(), shared, AutomationRunStatus.Running, finishedAt: null);
        stale.AutomationCreatedFacility = true;
        stale.CreatedAt = now.AddDays(-15);
        stale.StartedAt = now.AddDays(-15);
        var newer = Run(Guid.NewGuid(), shared, AutomationRunStatus.Running, finishedAt: null);
        newer.CreatedAt = now.AddHours(-1);
        newer.StartedAt = now.AddHours(-1);

        RunCleanupHelper.SelectStaleActiveAutomationFacilities(
            Facilities(shared),
            [stale, newer],
            now,
            TeardownRetention).Should().BeEmpty();
    }

    [Fact]
    public void Stale_and_old_terminal_runs_do_not_shield_a_shared_facility()
    {
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var shared = Guid.NewGuid().ToString();
        var stale = Run(Guid.NewGuid(), shared, AutomationRunStatus.Running, finishedAt: null);
        stale.AutomationCreatedFacility = true;
        stale.CreatedAt = now.AddDays(-20);
        stale.StartedAt = now.AddDays(-20);
        var oldTerminal = Run(Guid.NewGuid(), shared, AutomationRunStatus.Succeeded, now.AddDays(-20));
        oldTerminal.CreatedAt = now.AddDays(-21);

        RunCleanupHelper.SelectStaleActiveAutomationFacilities(
            Facilities(shared),
            [stale, oldTerminal],
            now,
            TeardownRetention).Should().Equal(shared);
    }

    [Fact]
    public void History_purge_selects_terminal_runs_past_retention()
    {
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var oldId = Guid.NewGuid();
        var recentId = Guid.NewGuid();
        var runs = new[]
        {
            Run(oldId, oldId.ToString(), AutomationRunStatus.Succeeded, finishedAt: now.AddDays(-15)),
            Run(recentId, recentId.ToString(), AutomationRunStatus.Failed, finishedAt: now.AddDays(-1))
        };

        RunCleanupHelper.SelectHistoryPurgeRuns(runs, now, TeardownRetention)
            .Select(r => r.RunId)
            .Should().Equal(oldId);
    }

    [Fact]
    public void History_purge_excludes_active_runs_even_when_old()
    {
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var activeId = Guid.NewGuid();
        var active = Run(activeId, activeId.ToString(), AutomationRunStatus.Running, finishedAt: null);
        active.CreatedAt = now.AddDays(-20);
        active.StartedAt = now.AddDays(-20);

        RunCleanupHelper.SelectHistoryPurgeRuns([active], now, TeardownRetention)
            .Should().BeEmpty();
    }

    [Fact]
    public void Custom_range_facilities_exclude_guid_tenants_without_an_automation_run()
    {
        var runId = Guid.NewGuid();
        var extra = Guid.NewGuid().ToString();
        var runs = new[]
        {
            Run(runId, runId.ToString(), AutomationRunStatus.Succeeded, finishedAt: DateTimeOffset.Parse("2026-08-10T12:00:00Z"))
        };

        RunCleanupHelper.SelectAutomationFacilitiesForRuns(
            Facilities(runId.ToString(), extra, "echs"),
            runs).Should().Equal(runId.ToString());
    }

    [Fact]
    public void Custom_range_selects_terminal_runs_in_utc_window()
    {
        var from = DateTimeOffset.Parse("2026-08-01T00:00:00Z");
        var to = DateTimeOffset.Parse("2026-08-15T00:00:00Z");
        var inRange = Guid.NewGuid();
        var outOfRange = Guid.NewGuid();
        var runs = new[]
        {
            Run(inRange, inRange.ToString(), AutomationRunStatus.Cancelled, finishedAt: DateTimeOffset.Parse("2026-08-10T12:00:00Z")),
            Run(outOfRange, outOfRange.ToString(), AutomationRunStatus.Succeeded, finishedAt: DateTimeOffset.Parse("2026-08-20T12:00:00Z"))
        };

        RunCleanupHelper.SelectRunsFinishedInRange(runs, from, to)
            .Select(r => r.RunId)
            .Should().Equal(inRange);
    }

    [Fact]
    public void RequireFacilityList_throws_when_tenant_list_is_not_success()
    {
        var act = () => RunCleanupHelper.RequireFacilityList(new LinkApiResponse<Dictionary<string, string>>
        {
            StatusCode = 500
        });

        act.Should().Throw<InvalidOperationException>().WithMessage("*HTTP 500*");
    }

    [Fact]
    public void RequireFacilityList_treats_204_as_empty()
    {
        RunCleanupHelper.RequireFacilityList(new LinkApiResponse<Dictionary<string, string>>
        {
            StatusCode = 204
        }).Should().BeEmpty();
    }

    [Fact]
    public void EnsureTenantFacilityRemoved_throws_when_facility_still_present()
    {
        var remaining = new LinkApiResponse<FacilityModel>
        {
            StatusCode = 200,
            Body = new FacilityModel { FacilityId = "leftover", IsDeleted = false }
        };

        var act = () => RunCleanupHelper.EnsureTenantFacilityRemoved(remaining, "leftover");
        act.Should().Throw<InvalidOperationException>().WithMessage("*left facility 'leftover' in place*");
    }

    [Fact]
    public void EnsureTenantFacilityRemoved_accepts_404_and_soft_deleted()
    {
        RunCleanupHelper.EnsureTenantFacilityRemoved(
            new LinkApiResponse<FacilityModel> { StatusCode = 404 },
            "gone");

        RunCleanupHelper.EnsureTenantFacilityRemoved(
            new LinkApiResponse<FacilityModel>
            {
                StatusCode = 200,
                Body = new FacilityModel { FacilityId = "gone", IsDeleted = true }
            },
            "gone");

        RunCleanupHelper.EnsureTenantFacilityRemoved(
            new LinkApiResponse<FacilityModel> { StatusCode = 204 },
            "gone");
    }

    [Fact]
    public void EnsureTenantFacilityRemoved_throws_when_tenant_forbids_the_get()
    {
        var act = () => RunCleanupHelper.EnsureTenantFacilityRemoved(
            new LinkApiResponse<FacilityModel> { StatusCode = 403 },
            "leftover");

        act.Should().Throw<InvalidOperationException>().WithMessage("*HTTP 403*");
    }

    [Fact]
    public void EnsureTenantFacilityRemoved_throws_when_tenant_get_fails()
    {
        var act = () => RunCleanupHelper.EnsureTenantFacilityRemoved(
            new LinkApiResponse<FacilityModel> { StatusCode = 500 },
            "leftover");

        act.Should().Throw<InvalidOperationException>().WithMessage("*HTTP 500*");
    }

    [Fact]
    public async Task AbortAndQuiesce_without_deactivate_does_not_soft_delete_schedules()
    {
        var report = new Mock<IReportServiceClient>(MockBehavior.Strict);
        var da = new Mock<IDataAcquisitionServiceClient>();
        da.Setup(c => c.CancelAcquisitionLogsByFilterAsync(It.IsAny<object>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<DataAcquisitionBulkActionResultApiModel> { StatusCode = 200, Body = new() });
        var census = new Mock<ICensusServiceClient>();
        census.Setup(c => c.DisableFacilityJobsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 200 });

        await RunCleanupHelper.AbortAndQuiesceFacilityAsync(
            new InMemoryPipelineAbortRegistry(),
            da.Object,
            census.Object,
            report.Object,
            new NullOutput(),
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            TimeSpan.FromDays(14),
            CancellationToken.None,
            deactivateSchedules: false);

        report.Verify(
            c => c.SoftDeleteScheduleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()),
            Times.Never);
        report.Verify(
            c => c.SetReportsDeletedStatusForFacilityAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()),
            Times.Never);
    }

    // LEGLINK-1236: the Report service refuses to delete a facility's reports while one is in progress. This
    // teardown has just stopped the pipeline, so it asks for the running reports to be deleted as well.
    [Fact]
    public async Task AbortAndQuiesce_with_deactivate_deletes_the_facility_reports_including_those_in_progress()
    {
        var facilityId = Guid.NewGuid().ToString();
        var reportId = Guid.NewGuid().ToString();
        var report = new Mock<IReportServiceClient>(MockBehavior.Strict);
        // Both deletes are pinned to allowInProgress true: the run's own report can be the one in progress.
        report.Setup(c => c.SoftDeleteScheduleAsync(reportId, It.IsAny<CancellationToken>(), true))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 204 })
            .Verifiable();
        report.Setup(c => c.SetReportsDeletedStatusForFacilityAsync(facilityId, true, It.IsAny<CancellationToken>(), true))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 204 })
            .Verifiable();
        var da = new Mock<IDataAcquisitionServiceClient>();
        da.Setup(c => c.CancelAcquisitionLogsByFilterAsync(It.IsAny<object>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<DataAcquisitionBulkActionResultApiModel> { StatusCode = 200, Body = new() });
        var census = new Mock<ICensusServiceClient>();
        census.Setup(c => c.DisableFacilityJobsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 200 });

        await RunCleanupHelper.AbortAndQuiesceFacilityAsync(
            new InMemoryPipelineAbortRegistry(),
            da.Object,
            census.Object,
            report.Object,
            new NullOutput(),
            facilityId,
            reportId,
            TimeSpan.FromDays(14),
            CancellationToken.None,
            deactivateSchedules: true);

        report.Verify();
    }

    // A report deleted while in progress is stored as Canceled and cannot be restored. Without the abort the
    // pipeline may still be working on it, so the deletes do not ask for reports in progress.
    [Fact]
    public async Task AbortAndQuiesce_does_not_delete_reports_in_progress_when_the_abort_fails()
    {
        var abort = new Mock<IPipelineAbortRegistry>();
        abort.Setup(a => a.AbortAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("redis down"));

        var (report, act) = QuiesceWithReportDeletes(abort.Object);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*pipeline abort flag*");
        VerifyReportDeletes(report, allowInProgress: false);
    }

    [Fact]
    public async Task AbortAndQuiesce_does_not_delete_reports_in_progress_without_an_abort_registry()
    {
        var (report, act) = QuiesceWithReportDeletes(abortRegistry: null);

        await act.Should().NotThrowAsync();
        VerifyReportDeletes(report, allowInProgress: false);
    }

    private const string QuiesceFacilityId = "5f0c7c7e-0b0a-4d3f-9a55-2c1d4e6f7a80";
    private const string QuiesceReportId = "0d9b2a34-6c1e-4f7a-8b21-9e3f5a7c1d42";

    private static (Mock<IReportServiceClient> Report, Func<Task> Act) QuiesceWithReportDeletes(IPipelineAbortRegistry? abortRegistry)
    {
        var report = new Mock<IReportServiceClient>();
        report.Setup(c => c.SoftDeleteScheduleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 204 });
        report.Setup(c => c.SetReportsDeletedStatusForFacilityAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 204 });
        var da = new Mock<IDataAcquisitionServiceClient>();
        da.Setup(c => c.CancelAcquisitionLogsByFilterAsync(It.IsAny<object>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse<DataAcquisitionBulkActionResultApiModel> { StatusCode = 200, Body = new() });
        var census = new Mock<ICensusServiceClient>();
        census.Setup(c => c.DisableFacilityJobsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 200 });

        Func<Task> act = () => RunCleanupHelper.AbortAndQuiesceFacilityAsync(
            abortRegistry,
            da.Object,
            census.Object,
            report.Object,
            new NullOutput(),
            QuiesceFacilityId,
            QuiesceReportId,
            TimeSpan.FromDays(14),
            CancellationToken.None,
            deactivateSchedules: true);

        return (report, act);
    }

    private static void VerifyReportDeletes(Mock<IReportServiceClient> report, bool allowInProgress)
    {
        report.Verify(c => c.SoftDeleteScheduleAsync(QuiesceReportId, It.IsAny<CancellationToken>(), allowInProgress), Times.Once);
        report.Verify(c => c.SoftDeleteScheduleAsync(QuiesceReportId, It.IsAny<CancellationToken>(), !allowInProgress), Times.Never);
        report.Verify(c => c.SetReportsDeletedStatusForFacilityAsync(QuiesceFacilityId, true, It.IsAny<CancellationToken>(), allowInProgress), Times.Once);
        report.Verify(c => c.SetReportsDeletedStatusForFacilityAsync(QuiesceFacilityId, true, It.IsAny<CancellationToken>(), !allowInProgress), Times.Never);
    }

    [Fact]
    public async Task CleanupCancelledRun_keeps_schedules_and_does_not_throw_when_quiesce_fails()
    {
        var da = new Mock<IDataAcquisitionServiceClient>();
        da.Setup(c => c.CancelAcquisitionLogsByFilterAsync(It.IsAny<object>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DA down"));
        var census = new Mock<ICensusServiceClient>();
        census.Setup(c => c.DisableFacilityJobsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 200 });
        var report = new Mock<IReportServiceClient>(MockBehavior.Strict);

        var act = async () => await RunCleanupHelper.CleanupCancelledRunAsync(
            da.Object,
            census.Object,
            report.Object,
            new InMemoryPipelineAbortRegistry(),
            new FhirDataLoader("http://localhost"),
            new NullOutput(),
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            TimeSpan.FromDays(14),
            CancellationToken.None);

        await act.Should().NotThrowAsync();
        report.Verify(
            c => c.SoftDeleteScheduleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()),
            Times.Never);
        report.Verify(
            c => c.SetReportsDeletedStatusForFacilityAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()),
            Times.Never);
    }

    [Fact]
    public async Task CleanupAfterRun_does_not_delete_when_the_run_did_not_succeed()
    {
        var facility = new Mock<IFacilityServiceClient>(MockBehavior.Strict);
        var normalization = new Mock<INormalizationServiceClient>(MockBehavior.Strict);
        var da = new Mock<IDataAcquisitionServiceClient>(MockBehavior.Strict);
        var query = new Mock<IQueryDispatchServiceClient>(MockBehavior.Strict);
        var report = new Mock<IReportServiceClient>(MockBehavior.Strict);

        await RunCleanupHelper.CleanupAfterRunAsync(
            new TestScenarioConfig { CleanupServiceData = true, CleanupFhirData = true },
            facility.Object,
            normalization.Object,
            da.Object,
            query.Object,
            report.Object,
            new FhirDataLoader("http://localhost"),
            new NullOutput(),
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            runSucceeded: false,
            new Mock<ICensusServiceClient>(MockBehavior.Strict).Object);
    }

    [Fact]
    public async Task CleanupAfterRun_removes_census_and_mappings_for_that_facility_only()
    {
        var facilityId = "f1a8c3b1-a643-4d74-9d97-e3c6dbe8b936";
        var otherId = "234db403-c799-4c12-b059-6c19a5689022";
        var (facility, normalization, da, query, report, census) = ServiceClients();

        await RunCleanupHelper.CleanupAfterRunAsync(
            new TestScenarioConfig { CleanupServiceData = true, CleanupFhirData = false },
            facility.Object,
            normalization.Object,
            da.Object,
            query.Object,
            report.Object,
            new FhirDataLoader("http://localhost"),
            new NullOutput(),
            facilityId,
            Guid.NewGuid().ToString(),
            runSucceeded: true,
            census.Object);

        census.Verify(c => c.DeleteCensusConfigAsync(facilityId, It.IsAny<CancellationToken>()), Times.Once);
        da.Verify(c => c.DeleteOrganizationLocationConfigurationsAsync(facilityId, It.IsAny<CancellationToken>()), Times.Once);
        da.Verify(c => c.DeleteOrganizationLocationMappingsAsync(facilityId, It.IsAny<CancellationToken>()), Times.Once);
        da.Verify(c => c.DeleteEncounterMappingsAsync(facilityId, It.IsAny<CancellationToken>()), Times.Once);
        census.Verify(c => c.DeleteCensusConfigAsync(otherId, It.IsAny<CancellationToken>()), Times.Never);
        da.Verify(c => c.DeleteOrganizationLocationConfigurationsAsync(otherId, It.IsAny<CancellationToken>()), Times.Never);
        da.Verify(c => c.DeleteOrganizationLocationMappingsAsync(otherId, It.IsAny<CancellationToken>()), Times.Never);
        da.Verify(c => c.DeleteEncounterMappingsAsync(otherId, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CleanupAfterRun_skips_census_and_mappings_when_service_cleanup_is_off()
    {
        var census = new Mock<ICensusServiceClient>(MockBehavior.Strict);
        var da = new Mock<IDataAcquisitionServiceClient>(MockBehavior.Strict);

        await RunCleanupHelper.CleanupAfterRunAsync(
            new TestScenarioConfig { CleanupServiceData = false, CleanupFhirData = false },
            new Mock<IFacilityServiceClient>(MockBehavior.Strict).Object,
            new Mock<INormalizationServiceClient>(MockBehavior.Strict).Object,
            da.Object,
            new Mock<IQueryDispatchServiceClient>(MockBehavior.Strict).Object,
            new Mock<IReportServiceClient>(MockBehavior.Strict).Object,
            new FhirDataLoader("http://localhost"),
            new NullOutput(),
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            runSucceeded: true,
            census.Object);
    }

    [Fact]
    public async Task DeleteRunConfigurations_accepts_a_missing_census_config()
    {
        var facilityId = Guid.NewGuid().ToString();
        var census = new Mock<ICensusServiceClient>();
        var da = new Mock<IDataAcquisitionServiceClient>();
        census.Setup(c => c.DeleteCensusConfigAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 404 });
        da.Setup(c => c.DeleteOrganizationLocationConfigurationsAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 202 });
        da.Setup(c => c.DeleteOrganizationLocationMappingsAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 202 });
        da.Setup(c => c.DeleteEncounterMappingsAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 202 });

        await FacilityConfigurationService.DeleteRunConfigurationsAsync(
            census.Object, da.Object, new NullOutput(), facilityId);

        da.Verify(c => c.DeleteEncounterMappingsAsync(facilityId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteRunConfigurations_removes_encounter_rows_before_location_mappings()
    {
        var facilityId = Guid.NewGuid().ToString();
        var order = new List<string>();
        var census = new Mock<ICensusServiceClient>();
        var da = new Mock<IDataAcquisitionServiceClient>();
        var ok = new LinkApiResponse { StatusCode = 202 };
        census.Setup(c => c.DeleteCensusConfigAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ok);
        da.Setup(c => c.DeleteOrganizationLocationConfigurationsAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ok);
        da.Setup(c => c.DeleteEncounterMappingsAsync(facilityId, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("encounter"))
            .ReturnsAsync(ok);
        da.Setup(c => c.DeleteOrganizationLocationMappingsAsync(facilityId, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("location"))
            .ReturnsAsync(ok);

        await FacilityConfigurationService.DeleteRunConfigurationsAsync(
            census.Object, da.Object, new NullOutput(), facilityId);

        order.Should().Equal("encounter", "location");
    }

    [Fact]
    public async Task DeleteRunConfigurations_stops_when_census_delete_fails()
    {
        var facilityId = Guid.NewGuid().ToString();
        var census = new Mock<ICensusServiceClient>();
        var da = new Mock<IDataAcquisitionServiceClient>(MockBehavior.Strict);
        census.Setup(c => c.DeleteCensusConfigAsync(facilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LinkApiResponse { StatusCode = 500 });

        var act = async () => await FacilityConfigurationService.DeleteRunConfigurationsAsync(
            census.Object, da.Object, new NullOutput(), facilityId);

        await act.Should().ThrowAsync<InvalidOperationException>();
        da.Verify(
            c => c.DeleteOrganizationLocationConfigurationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task DeleteRunConfigurations_refuses_a_blank_facility_id()
    {
        var census = new Mock<ICensusServiceClient>(MockBehavior.Strict);
        var da = new Mock<IDataAcquisitionServiceClient>(MockBehavior.Strict);

        var act = async () => await FacilityConfigurationService.DeleteRunConfigurationsAsync(
            census.Object, da.Object, new NullOutput(), "  ");

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private static (
        Mock<IFacilityServiceClient> Facility,
        Mock<INormalizationServiceClient> Normalization,
        Mock<IDataAcquisitionServiceClient> DataAcquisition,
        Mock<IQueryDispatchServiceClient> QueryDispatch,
        Mock<IReportServiceClient> Report,
        Mock<ICensusServiceClient> Census) ServiceClients()
    {
        var ok = new LinkApiResponse { StatusCode = 202 };
        var facility = new Mock<IFacilityServiceClient>();
        facility.Setup(c => c.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        var normalization = new Mock<INormalizationServiceClient>();
        normalization.Setup(c => c.DeleteFacilityOperationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        var da = new Mock<IDataAcquisitionServiceClient>();
        da.Setup(c => c.DeleteQueryPlanAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.DeleteFhirListConfigurationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.DeleteFhirQueryConfigurationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.SoftDeleteLogsByFacilityAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.DeleteOrganizationLocationConfigurationsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.DeleteOrganizationLocationMappingsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        da.Setup(c => c.DeleteEncounterMappingsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        var query = new Mock<IQueryDispatchServiceClient>();
        query.Setup(c => c.DeleteQueryDispatchConfigurationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        var report = new Mock<IReportServiceClient>();
        report.Setup(c => c.SoftDeleteScheduleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>())).ReturnsAsync(ok);
        var census = new Mock<ICensusServiceClient>();
        census.Setup(c => c.DeleteCensusConfigAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(ok);
        return (facility, normalization, da, query, report, census);
    }

    [Fact]
    public async Task ClearFacilityAbortForNewRun_clears_facility_and_keeps_the_previous_report()
    {
        var registry = new InMemoryPipelineAbortRegistry();
        var facilityId = "10765";
        var previousReportId = Guid.NewGuid().ToString();

        await registry.AbortAsync(facilityId, reportId: null, TimeSpan.FromDays(14));
        await registry.AbortAsync(facilityId: null, previousReportId, TimeSpan.FromDays(14));

        (await registry.IsAbortedAsync(facilityId, reportId: null)).Should().BeTrue();

        await RunCleanupHelper.ClearFacilityAbortForNewRunAsync(registry, facilityId);

        (await registry.IsAbortedAsync(facilityId, reportId: null)).Should().BeFalse();
        (await registry.IsAbortedAsync(facilityId: null, previousReportId)).Should().BeTrue();
    }

    [Fact]
    public async Task ClearFacilityAbortForNewRun_ignores_a_missing_registry_or_facility()
    {
        var act = async () =>
        {
            await RunCleanupHelper.ClearFacilityAbortForNewRunAsync(null, "10765");
            await RunCleanupHelper.ClearFacilityAbortForNewRunAsync(new InMemoryPipelineAbortRegistry(), " ");
        };

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public void IsAutomationFacilityId_accepts_guids_only()
    {
        RunCleanupHelper.IsAutomationFacilityId(Guid.NewGuid().ToString()).Should().BeTrue();
        RunCleanupHelper.IsAutomationFacilityId("b3310bbb-d0ab-4d49-8351-aabbee62662d").Should().BeTrue();
        RunCleanupHelper.IsAutomationFacilityId("echs").Should().BeFalse();
        RunCleanupHelper.IsAutomationFacilityId("census-b3310bbb-d0ab-4d49-8351-aabbee62662d-admit-24to48").Should().BeFalse();
        RunCleanupHelper.IsAutomationFacilityId(null).Should().BeFalse();
        RunCleanupHelper.IsAutomationFacilityId("").Should().BeFalse();
        RunCleanupHelper.IsAutomationFacilityId("10765").Should().BeFalse();
        RunCleanupHelper.IsAutomationFacilityId("48291").Should().BeFalse();
        RunCleanupHelper.IsFiveDigitFacilityId("48291").Should().BeTrue();
        RunCleanupHelper.IsFiveDigitFacilityId("10765").Should().BeTrue();
        RunCleanupHelper.IsFiveDigitFacilityId("1076").Should().BeFalse();
        RunCleanupHelper.IsFiveDigitFacilityId("107650").Should().BeFalse();
        RunCleanupHelper.IsFiveDigitFacilityId("echs").Should().BeFalse();
    }

    [Fact]
    public void Five_digit_facility_with_no_run_is_not_selected()
    {
        SelectQuiesce(Facilities("10765"), []).Should().BeEmpty();
        SelectTeardown(Facilities("10765"), []).Should().BeEmpty();
    }

    [Fact]
    public void Finished_five_digit_facility_is_torn_down_and_the_run_id_is_not()
    {
        var runId = Guid.NewGuid();
        var facilityId = "48291";
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var run = Run(runId, facilityId, AutomationRunStatus.Succeeded, finishedAt: now.AddDays(-15));
        run.AutomationCreatedFacility = true;

        SelectTeardown(Facilities(facilityId, runId.ToString(), "10765"), [run], now)
            .Should().Equal(facilityId);
    }

    [Fact]
    public void Five_digit_facility_without_the_created_marker_is_not_selected()
    {
        var runId = Guid.NewGuid();
        var now = DateTimeOffset.Parse("2026-08-28T20:00:00Z");
        var run = Run(runId, "48291", AutomationRunStatus.Succeeded, finishedAt: now.AddDays(-15));

        SelectTeardown(Facilities("48291", runId.ToString()), [run], now).Should().BeEmpty();
    }

    [Fact]
    public void Active_five_digit_facility_is_protected()
    {
        var run = Run(Guid.NewGuid(), "48291", AutomationRunStatus.Running, finishedAt: null);
        run.AutomationCreatedFacility = true;

        SelectQuiesce(Facilities("48291"), [run]).Should().BeEmpty();
    }

    private static IReadOnlyList<string> SelectQuiesce(
        Dictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset? now = null)
        => RunCleanupHelper.SelectQuiesceAutomationFacilities(
            facilities,
            runs,
            now ?? DateTimeOffset.Parse("2026-08-28T20:00:00Z"),
            QuiesceGrace);

    private static IReadOnlyList<string> SelectTeardown(
        Dictionary<string, string> facilities,
        IReadOnlyList<AutomationRunSummary> runs,
        DateTimeOffset? now = null)
        => RunCleanupHelper.SelectTeardownAutomationFacilities(
            facilities,
            runs,
            now ?? DateTimeOffset.Parse("2026-08-28T20:00:00Z"),
            TeardownRetention);

    private static Dictionary<string, string> Facilities(params string[] ids)
        => ids.ToDictionary(id => id, id => $"Facility {id}");

    private static AutomationRunSummary Run(
        Guid runId,
        string facilityId,
        AutomationRunStatus status,
        DateTimeOffset? finishedAt)
        => new()
        {
            RunId = runId,
            RunName = "test",
            Status = status,
            FacilityId = facilityId,
            CreatedAt = DateTimeOffset.Parse("2026-08-28T10:00:00Z"),
            FinishedAt = finishedAt,
        };

    private sealed class NullOutput : IAutomationOutput
    {
        public void WriteLine(string message) { }
        public void WriteLine(string format, params object[] args) { }
    }
}

using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using Link.UI.Models;
using Link.UI.Services;
using Xunit;

namespace Link.UI.Tests;

/// <summary>Report page progress: stage, pipeline counts, submission breakdown, patients per measure, time to submit.</summary>
public class ReportProgressTests
{
    private static readonly DateTime Now = new(2026, 10, 11, 23, 30, 0, DateTimeKind.Utc);
    private const string Ip = "NHSNAcuteCareHospitalMonthlyInitialPopulation";

    // The older schedule status is left at its default (New) throughout: the progress view does not read it.
    // A completed report gets its completed date unless filesReady is false: the date is stamped once the
    // report's files are whole, which is after the status turns Completed.
    private static ReportScheduleApiModel Schedule(ReportStatus? status, DateTime? created = null, DateTime? submitted = null, bool jobHasRun = true, bool filesReady = true) => new()
    {
        Id = Guid.NewGuid(),
        FacilityId = "mercy-general",
        ReportTypes = [Ip],
        ReportStartDate = new DateTime(2022, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        ReportEndDate = new DateTime(2022, 12, 31, 23, 59, 59, DateTimeKind.Utc),
        CreateDate = created ?? new DateTime(2026, 10, 11, 23, 0, 0, DateTimeKind.Utc),
        SubmitReportDateTime = submitted,
        ReportStatus = status,
        EndOfReportPeriodJobHasRun = jobHasRun,
        CompletedDate = filesReady && status is ReportStatus.Completed or ReportStatus.CompletedNotSubmitted ? new DateTimeOffset(Now) : null
    };

    private static ReportEntrySummaryApiModel Entries(int identified, int pending, int passed, int submitted, int submitting = 0) => new()
    {
        ReportTypeCounts = new() { [Ip] = identified + pending + passed },
        ReportingStatusCounts = new()
        {
            ["PatientIdentified"] = identified,
            ["PendingValidation"] = pending,
            ["PassedValidation"] = passed
        },
        SubmissionStatusCounts = new() { ["Submitted"] = submitted, ["Submitting"] = submitting }
    };

    private static DataAcquisitionReportSummaryApiModel Acquisition(int completed, int processing) => new()
    {
        TotalLogs = completed + processing,
        TotalPatients = 20,
        TotalResourcesAcquired = 600,
        StatusCounts =
        [
            new() { Status = "Completed", Count = completed },
            new() { Status = "Processing", Count = processing }
        ]
    };

    [Fact]
    public void In_progress_report_shows_the_first_stage_still_working_with_running_counts()
    {
        var progress = ReportProgressService.Build(
            Schedule(ReportStatus.Pending),
            Entries(identified: 7, pending: 3, passed: 10, submitted: 0),
            null,
            Acquisition(completed: 200, processing: 20),
            new NormalizationReportSummaryApiModel { Passes = 200, ResourcesNormalized = 590, LastNormalizedUtc = Now.AddSeconds(-10) },
            new Dictionary<string, int> { [Ip] = 10 },
            Now);

        Assert.False(progress.Terminal);
        Assert.Equal("Data acquisition", progress.Stage);
        var rows = progress.Pipeline.ToDictionary(r => r.Key);
        Assert.Equal(PipelineState.Active, rows["acquisition"].State);
        Assert.Equal(20, rows["acquisition"].Pending);
        Assert.Equal(PipelineState.Active, rows["normalization"].State);
        Assert.Equal(PipelineState.Active, rows["evaluation"].State);
        Assert.Equal(7, rows["evaluation"].Pending);
        Assert.Equal(3, rows["validation"].Pending);
        Assert.Contains(rows["normalization"].Counts, c => c.Label == "Resources" && c.Value == 590);
        Assert.True(progress.TimeToSubmitRunning);
        Assert.Equal(TimeSpan.FromMinutes(30), progress.TimeToSubmit);
        var measure = Assert.Single(progress.Measures);
        Assert.Equal(20, measure.Patients);
        Assert.Equal(13, measure.Evaluated);
        Assert.Equal(10, measure.InitialPopulation);
    }

    [Fact]
    public void Submitted_report_is_final_and_time_to_submit_runs_from_the_later_of_period_end_and_creation()
    {
        var created = new DateTime(2026, 10, 11, 23, 0, 0, DateTimeKind.Utc);
        var progress = ReportProgressService.Build(
            Schedule(ReportStatus.Completed, created, created.AddMinutes(4)),
            Entries(0, 0, 20, 20), null, Acquisition(220, 0),
            new NormalizationReportSummaryApiModel { Passes = 220, ResourcesNormalized = 653 },
            new Dictionary<string, int> { [Ip] = 20 }, Now);

        Assert.True(progress.Terminal);
        Assert.Equal("Submitted", progress.Stage);
        Assert.All(progress.Pipeline, r => Assert.Equal(PipelineState.Done, r.State));
        Assert.Equal(TimeSpan.FromMinutes(4), progress.TimeToSubmit);
        Assert.False(progress.TimeToSubmitRunning);
        var slice = Assert.Single(progress.Submission);
        Assert.Equal("Submitted", slice.Name);
        Assert.Equal("var(--au-success)", slice.Color);
    }

    [Fact]
    public void Report_created_before_its_period_ended_measures_from_the_period_end()
    {
        var schedule = Schedule(ReportStatus.Completed, new DateTime(2022, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2023, 1, 1, 1, 0, 1, DateTimeKind.Utc));
        var progress = ReportProgressService.Build(schedule, Entries(0, 0, 1, 1), null, null, null, null, Now);
        Assert.Equal(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(2), progress.TimeToSubmit);
    }

    [Fact]
    public void Unreachable_services_render_as_not_available_instead_of_failing()
    {
        var progress = ReportProgressService.Build(Schedule(ReportStatus.Pending), null, null, null, null, null, Now);
        Assert.All(progress.Pipeline, r => Assert.Equal(PipelineState.Unavailable, r.State));
        Assert.False(progress.SubmissionAvailable);
        Assert.False(progress.MeasuresAvailable);
        Assert.Equal(5, progress.Unavailable.Count);
        Assert.Null(progress.Measures.Single().Evaluated);
    }

    [Fact]
    public void Initial_population_comes_from_the_same_group_populations_as_the_populations_tab()
    {
        var map = ReportProgressService.InitialPopulationByType(
        [
            new ReportPopulationApiModel
            {
                ReportType = Ip,
                GroupPopulations =
                [
                    new GroupPopulationApiModel { PopulationId = "initial-population", TotalPopulationCount = 12 },
                    new GroupPopulationApiModel { PopulationId = "denominator", TotalPopulationCount = 9 }
                ]
            }
        ]);
        Assert.Equal(12, map[Ip]);
    }

    [Fact]
    public void Validation_stays_live_for_a_grace_window_after_submission()
    {
        FacilityReportRow Row(ReportStatus? status, DateTime? submitted, bool filesReady = true) =>
            FacilityViewService.ToReportRow(Schedule(status, submitted: submitted, filesReady: filesReady), census: null, population: null);
        Assert.False(ReportProgressService.ValidationSettled(Row(ReportStatus.Pending, null), Now));
        Assert.False(ReportProgressService.ValidationSettled(Row(ReportStatus.Completed, Now.AddMinutes(-1)), Now));
        Assert.True(ReportProgressService.ValidationSettled(Row(ReportStatus.Completed, Now.AddMinutes(-4)), Now));
        // Completed, but its files are not whole yet: still live.
        Assert.False(ReportProgressService.ValidationSettled(Row(ReportStatus.Completed, Now.AddMinutes(-4), filesReady: false), Now));
        // A failed or aborted report was never submitted, so there is no grace window to wait out.
        Assert.True(ReportProgressService.ValidationSettled(Row(ReportStatus.Failure, null), Now));
        Assert.True(ReportProgressService.ValidationSettled(Row(ReportStatus.Canceled, null), Now));
        // Nothing is assumed about a report with no report status.
        Assert.False(ReportProgressService.ValidationSettled(Row(null, null), Now));
        Assert.True(ReportProgressService.ValidationSettled(null, Now));
    }

    // Nothing more will happen to a failed or aborted report, or to a completed one once its completed date
    // is stamped. The status turns Completed before that, and the page must keep refreshing until Download
    // is available. Pending and no status are not final.
    [Theory]
    [InlineData(ReportStatus.Completed, true, true)]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, true)]
    [InlineData(ReportStatus.Completed, false, false)]
    [InlineData(ReportStatus.CompletedNotSubmitted, false, false)]
    [InlineData(ReportStatus.Failure, false, true)]
    [InlineData(ReportStatus.Canceled, false, true)]
    [InlineData(ReportStatus.Pending, false, false)]
    [InlineData(ReportStatus.Pending, true, false)]
    [InlineData(null, false, false)]
    [InlineData(null, true, false)]
    public void A_report_is_final_once_nothing_more_will_happen_to_it(ReportStatus? status, bool hasCompletedDate, bool final)
    {
        var schedule = Schedule(status);
        schedule.CompletedDate = hasCompletedDate ? new DateTimeOffset(Now) : null;

        Assert.Equal(final, ReportProgressService.IsTerminal(status, schedule.CompletedDate));
        Assert.Equal(final, ReportProgressService.Build(schedule, null, null, null, null, null, Now).Terminal);

        // The row and the live rules give the same answer, and it agrees with the Download link: a completed
        // report stops refreshing exactly when it can be downloaded.
        var row = FacilityViewService.ToReportRow(schedule, census: null, population: null);
        Assert.Equal(final, row.Final);
        Assert.Equal(final, ReportLiveRules.StopPolling(new ReportDetailModel { Report = row }));
        if (status is ReportStatus.Completed or ReportStatus.CompletedNotSubmitted)
            Assert.Equal(final, row.DownloadBlockedReason is null);
    }

    // A completed report whose files are not whole yet is still being finished.
    [Theory]
    [InlineData(ReportStatus.Completed)]
    [InlineData(ReportStatus.CompletedNotSubmitted)]
    public void A_completed_report_without_its_completed_date_is_still_being_finished(ReportStatus status)
    {
        var progress = ReportProgressService.Build(
            Schedule(status, filesReady: false), Entries(0, 0, 5, 5), null, null, null, null, Now);

        Assert.False(progress.Terminal);
        Assert.Equal("Finishing the report", progress.Stage);
        Assert.Equal("au-badge-active", progress.StageBadge);
    }

    // An aborted report is final, but its work did not run to the end: its stages are not shown as done.
    [Fact]
    public void An_aborted_report_is_final_and_its_unfinished_stages_are_not_done()
    {
        var progress = ReportProgressService.Build(
            Schedule(ReportStatus.Canceled), new ReportEntrySummaryApiModel(), null, Acquisition(0, 0),
            new NormalizationReportSummaryApiModel(), null, Now);

        Assert.True(progress.Terminal);
        Assert.Equal("Canceled", progress.Stage);
        Assert.False(progress.TimeToSubmitRunning);
        Assert.DoesNotContain(progress.Pipeline, row => row.State == PipelineState.Done);
    }

    // A failed report ran to the end, so its stages are done.
    [Fact]
    public void A_failed_report_is_final_and_its_stages_are_done()
    {
        var progress = ReportProgressService.Build(
            Schedule(ReportStatus.Failure), new ReportEntrySummaryApiModel(), null, Acquisition(0, 0),
            new NormalizationReportSummaryApiModel(), null, Now);

        Assert.True(progress.Terminal);
        Assert.Equal("Failed", progress.Stage);
        Assert.All(progress.Pipeline, row => Assert.Equal(PipelineState.Done, row.State));
    }

    // The stage and its pill come from the report status. No service is reachable here, so no stage is at work.
    [Theory]
    [InlineData(ReportStatus.Completed, true, "Submitted", "au-badge-success")]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, "Completed, not submitted", "au-badge-muted")]
    [InlineData(ReportStatus.Failure, true, "Failed", "au-badge-danger")]
    [InlineData(ReportStatus.Canceled, true, "Canceled", "au-badge-warning")]
    [InlineData(ReportStatus.Pending, false, "Collecting census", "au-badge-active")]
    [InlineData(ReportStatus.Pending, true, "Collecting census", "au-badge-active")]
    [InlineData(null, true, "Not recorded", "au-badge-muted")]
    public void Stage_and_pill_come_from_the_report_status(ReportStatus? status, bool jobHasRun, string stage, string pill)
    {
        var progress = ReportProgressService.Build(Schedule(status, jobHasRun: jobHasRun), null, null, null, null, null, Now);

        Assert.Equal(stage, progress.Stage);
        Assert.Equal(pill, progress.StageBadge);
    }

    // An in-progress report that has patients and no stage at work is being finished; a recurring report
    // still inside its reporting period is collecting census whatever it holds.
    [Theory]
    [InlineData(true, "Finishing the report")]
    [InlineData(false, "Collecting census")]
    public void A_pending_report_with_patients_and_no_stage_at_work(bool jobHasRun, string stage)
    {
        var progress = ReportProgressService.Build(
            Schedule(ReportStatus.Pending, jobHasRun: jobHasRun),
            Entries(identified: 0, pending: 0, passed: 5, submitted: 5),
            null, null, null, null, Now);

        Assert.DoesNotContain(progress.Pipeline, row => row.State == PipelineState.Active);
        Assert.Equal(stage, progress.Stage);
        Assert.Equal("au-badge-active", progress.StageBadge);
    }

    // A stage that is still working names the stage, also for a report with no report status.
    [Theory]
    [InlineData(ReportStatus.Pending)]
    [InlineData(null)]
    public void A_stage_at_work_names_the_stage(ReportStatus? status)
    {
        var progress = ReportProgressService.Build(
            Schedule(status), Entries(identified: 7, pending: 3, passed: 10, submitted: 0), null,
            Acquisition(completed: 200, processing: 20), null, null, Now);

        Assert.Equal("Data acquisition", progress.Stage);
        Assert.Equal("au-badge-active", progress.StageBadge);
    }

    [Fact]
    public void Per_measure_evaluated_is_blank_mid_run_when_several_measures_share_the_report()
    {
        var schedule = Schedule(ReportStatus.Pending);
        schedule.ReportTypes = [Ip, "OtherMeasure"];
        var entries = Entries(identified: 4, pending: 0, passed: 6, submitted: 0);
        entries.ReportTypeCounts["OtherMeasure"] = 10;
        var progress = ReportProgressService.Build(schedule, entries, null, null, null, null, Now);
        Assert.All(progress.Measures, m => Assert.Equal(10, m.Patients));
        Assert.All(progress.Measures, m => Assert.Null(m.Evaluated));
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Link.UI")))
            dir = dir.Parent;
        return dir!.FullName;
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([Root(), "Link.UI", .. parts]));

    [Fact]
    public void Report_page_and_validation_update_live_and_stop_when_final()
    {
        var report = Read("Views", "Tenants", "Report.cshtml");
        Assert.DoesNotContain("<div class=\"card-header\">Patients</div>", report);
        Assert.Contains("_ReportLive", report);

        var live = Read("Views", "Tenants", "_ReportLive.cshtml");
        Assert.Contains("data-au-refresh=", live);
        Assert.Contains("data-au-final", live);

        var validation = Read("Views", "Reports", "Validation.cshtml");
        Assert.Contains("id=\"validation-live\"", validation);
        Assert.Contains("data-au-final", validation);

        var js = Read("wwwroot", "js", "live-region.js");
        Assert.Contains("fresh.hasAttribute(\"data-au-final\")", js);
        Assert.Contains("clearInterval(node._auTimer)", js);
    }
}
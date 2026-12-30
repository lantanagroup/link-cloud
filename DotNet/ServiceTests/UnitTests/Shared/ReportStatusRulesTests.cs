using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Extensions;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

/// <summary>
/// LEGLINK-1236: what can be done with a report is decided by its lifecycle status, and by nothing else
/// about the older schedule status. The Report service, the Admin BFF and the Submission service all read
/// these rules, and the Admin UI mirrors them (interfaces/report/report-status.ts), so this table is the
/// one place the behaviour is pinned.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportStatusRulesTests
{
    private static readonly DateTimeOffset CompletedOn = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    // status, endOfReportPeriodJobHasRun, canAbort, canCleanUp, canRerun
    public static TheoryData<ReportStatus?, bool, bool, bool, bool> LiveReports => new()
    {
        // Pending alone does not decide: a recurring report inside its period is cleaned up, a report
        // in progress is aborted.
        { ReportStatus.Pending, false, false, true, false },
        { ReportStatus.Pending, true, true, false, false },
        { ReportStatus.Completed, true, false, true, true },
        { ReportStatus.CompletedNotSubmitted, true, false, true, true },
        { ReportStatus.Failure, true, false, true, true },
        { ReportStatus.Canceled, true, false, false, false },
        { ReportStatus.Canceled, false, false, false, false },
        // A report from before the status existed, not yet backfilled: nothing is assumed about it.
        { null, true, false, false, false },
        { null, false, false, false, false }
    };

    [Theory]
    [MemberData(nameof(LiveReports))]
    public void A_report_that_is_not_deleted_offers_what_its_status_allows(
        ReportStatus? status, bool endOfReportPeriodJobHasRun, bool canAbort, bool canCleanUp, bool canRerun)
    {
        Assert.Equal(canAbort, ReportStatusRules.CanAbort(status, endOfReportPeriodJobHasRun, isDeleted: false));
        Assert.Equal(canCleanUp, ReportStatusRules.CanCleanUp(status, endOfReportPeriodJobHasRun, isDeleted: false));
        Assert.Equal(canRerun, ReportStatusRules.CanRerun(status, isDeleted: false));
        Assert.False(ReportStatusRules.CanRestore(status, endOfReportPeriodJobHasRun, isDeleted: false));
        // A report is stopped or cleaned up, never offered both.
        Assert.False(canAbort && canCleanUp);
    }

    [Theory]
    [MemberData(nameof(LiveReports))]
    public void A_deleted_report_can_be_restored_exactly_when_it_could_have_been_cleaned_up(
        ReportStatus? status, bool endOfReportPeriodJobHasRun, bool canAbort, bool canCleanUp, bool canRerun)
    {
        _ = canAbort;
        _ = canRerun;

        Assert.Equal(canCleanUp, ReportStatusRules.CanRestore(status, endOfReportPeriodJobHasRun, isDeleted: true));
        Assert.False(ReportStatusRules.CanAbort(status, endOfReportPeriodJobHasRun, isDeleted: true));
        Assert.False(ReportStatusRules.CanCleanUp(status, endOfReportPeriodJobHasRun, isDeleted: true));
        Assert.False(ReportStatusRules.CanRerun(status, isDeleted: true));
    }

    [Fact]
    public void Every_declared_status_is_classified()
    {
        var classified = LiveReports.Select(row => (ReportStatus?)row[0]).Where(status => status.HasValue).Distinct();

        Assert.Equal(Enum.GetValues<ReportStatus>().Cast<ReportStatus?>().OrderBy(s => s), classified.OrderBy(s => s));
    }

    [Theory]
    [InlineData(ReportStatus.Pending, false)]
    [InlineData(ReportStatus.Completed, true)]
    // LEGLINK-2214: a report that finished without submission was never mid flight.
    [InlineData(ReportStatus.CompletedNotSubmitted, true)]
    [InlineData(ReportStatus.Failure, true)]
    public void A_restorable_report_has_no_blocked_reason(ReportStatus status, bool endOfReportPeriodJobHasRun)
    {
        Assert.Null(ReportStatusRules.RestoreBlockedReason(status, endOfReportPeriodJobHasRun));
    }

    [Fact]
    public void A_report_deleted_while_in_progress_is_blocked_as_deleted_mid_flight()
    {
        Assert.Equal(ReportStatusRules.RestoreBlockedDetail,
            ReportStatusRules.RestoreBlockedReason(ReportStatus.Pending, endOfReportPeriodJobHasRun: true));
        Assert.Equal(ReportStatusRules.RestoreBlockedDetail,
            ReportStatusRules.RestoreBlockedReason(ReportStatus.Canceled, endOfReportPeriodJobHasRun: true));
        // Link.UI and the Admin UI show this text; it must stay what the older rule returned.
        Assert.Equal(ScheduleStatusExtensions.RestoreBlockedDetail, ReportStatusRules.RestoreBlockedDetail);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_report_with_no_status_is_blocked_and_says_that_is_why(bool endOfReportPeriodJobHasRun)
    {
        Assert.Equal(ReportStatusRules.RestoreNoStatusDetail,
            ReportStatusRules.RestoreBlockedReason(null, endOfReportPeriodJobHasRun));
    }

    [Theory]
    [InlineData(ReportStatus.Completed, true, true)]
    [InlineData(ReportStatus.CompletedNotSubmitted, true, true)]
    // The status turns Completed when the last patient is final, before the manifest is written. The
    // completed date is stamped only once the report's files are whole.
    [InlineData(ReportStatus.Completed, false, false)]
    [InlineData(ReportStatus.CompletedNotSubmitted, false, false)]
    // A Failure report never gets a manifest, so it has nothing to download.
    [InlineData(ReportStatus.Failure, true, false)]
    [InlineData(ReportStatus.Pending, true, false)]
    [InlineData(ReportStatus.Canceled, true, false)]
    [InlineData(null, true, false)]
    public void A_report_downloads_only_when_completed_and_its_files_are_whole(
        ReportStatus? status, bool hasCompletedDate, bool expected)
    {
        Assert.Equal(expected, ReportStatusRules.CanDownload(status, hasCompletedDate ? CompletedOn : null));
    }

    [Fact]
    public void A_patient_downloads_only_when_submitted_or_finished_without_submission()
    {
        foreach (var status in Enum.GetValues<PatientReportingStatus>())
        {
            var expected = status is PatientReportingStatus.Submitted or PatientReportingStatus.NotSubmitted;
            Assert.Equal(expected, ReportStatusRules.CanDownloadPatientFiles(status));
        }

        Assert.False(ReportStatusRules.CanDownloadPatientFiles(null));
    }
}

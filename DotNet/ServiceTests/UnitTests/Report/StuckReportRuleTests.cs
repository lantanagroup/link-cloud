using LantanaGroup.Link.Report.Domain;
using ReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

namespace UnitTests.Report;

/// <summary>
/// Covers <see cref="StuckReportRule"/>: which reports count as stuck, and from when. The rule reads the report
/// status and whether the report is ad hoc; the older schedule status is not an input.
/// </summary>
[Trait("Category", "UnitTests")]
public class StuckReportRuleTests
{
    private const bool AdHoc = true;
    private const bool Scheduled = false;

    private static readonly TimeSpan Threshold = TimeSpan.FromDays(7);
    private static readonly DateTimeOffset PeriodEnd = new(2027, 3, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly DateTime CreatedBeforePeriodEnd = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void StuckDate_PeriodEndIsLater_CountsFromPeriodEnd()
    {
        var stuckDate = StuckReportRule.StuckDate(Scheduled, CreatedBeforePeriodEnd, PeriodEnd, Threshold);

        Assert.Equal(PeriodEnd + Threshold, stuckDate);
    }

    // A report scheduled for a period that has already ended is created after its period end.
    [Fact]
    public void StuckDate_CreationIsLater_CountsFromCreation()
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);

        var stuckDate = StuckReportRule.StuckDate(Scheduled, created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    // LEGLINK-2045: an ad hoc report starts when it is requested and does not wait for its reporting period to
    // end, so the period end must not delay the date, whichever side of the creation date it is on.
    [Theory]
    [InlineData(2027, 3, 31)] // The period ends after the report was created.
    [InlineData(2027, 2, 28)] // The period ended before the report was created.
    public void StuckDate_AdHoc_CountsFromCreationWhateverThePeriodEnd(int endYear, int endMonth, int endDay)
    {
        var periodEnd = new DateTimeOffset(endYear, endMonth, endDay, 23, 59, 59, TimeSpan.Zero);

        var stuckDate = StuckReportRule.StuckDate(AdHoc, CreatedBeforePeriodEnd, periodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 3, 8, 0, 0, 0, TimeSpan.Zero), stuckDate);
    }

    // The creation date comes back from the database with no kind. Reading it as local time would move the
    // stuck date by the machine's UTC offset.
    [Theory]
    [InlineData(AdHoc, DateTimeKind.Unspecified)]
    [InlineData(AdHoc, DateTimeKind.Local)]
    [InlineData(AdHoc, DateTimeKind.Utc)]
    [InlineData(Scheduled, DateTimeKind.Unspecified)]
    [InlineData(Scheduled, DateTimeKind.Local)]
    [InlineData(Scheduled, DateTimeKind.Utc)]
    public void StuckDate_CreationDateOfAnyKind_IsReadAsUtc(bool isAdHoc, DateTimeKind kind)
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, kind);

        var stuckDate = StuckReportRule.StuckDate(isAdHoc, created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Fact]
    public void StuckDate_PeriodEndWithAnOffset_IsReturnedInUtc()
    {
        var periodEnd = new DateTimeOffset(2027, 3, 31, 19, 0, 0, TimeSpan.FromHours(-5));

        var stuckDate = StuckReportRule.StuckDate(Scheduled, CreatedBeforePeriodEnd, periodEnd, Threshold);

        Assert.Equal(TimeSpan.Zero, stuckDate.Offset);
        Assert.Equal(new DateTimeOffset(2027, 4, 8, 0, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Fact]
    public void StuckSince_PendingAndPastTheThreshold_ReturnsTheStuckDate()
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(1);

        var stuckSince = StuckReportRule.StuckSince(
            ReportStatus.Pending, false, Scheduled, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(PeriodEnd + Threshold, stuckSince);
    }

    // LEGLINK-2045: the report seen on test. Its reporting period had not ended, so the old rule did not flag it.
    [Fact]
    public void StuckSince_AdHocWithThePeriodStillOpen_IsStuckOnceTheThresholdHasPassedSinceCreation()
    {
        var created = new DateTime(2027, 3, 15, 12, 40, 0, DateTimeKind.Utc);
        var periodEnd = new DateTimeOffset(2027, 3, 31, 23, 59, 59, TimeSpan.Zero);
        var now = new DateTimeOffset(2027, 3, 22, 12, 40, 1, TimeSpan.Zero);

        var stuckSince = StuckReportRule.StuckSince(ReportStatus.Pending, false, AdHoc, created, periodEnd, Threshold, now);

        Assert.True(now < periodEnd);
        Assert.Equal(new DateTimeOffset(2027, 3, 22, 12, 40, 0, TimeSpan.Zero), stuckSince);
    }

    // A scheduled report cannot finish before its period ends, so an open period still holds it back.
    [Fact]
    public void StuckSince_ScheduledWithThePeriodStillOpen_IsNotStuck()
    {
        var now = PeriodEnd.AddDays(-1);

        Assert.True(new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold < now);
        Assert.Null(StuckReportRule.StuckSince(
            ReportStatus.Pending, false, Scheduled, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    // A finished report is never stuck. Failure is finished: every patient has finished and at least one of
    // them failed, so nothing more will happen to the report. Canceled is an aborted report.
    [Theory]
    [InlineData(ReportStatus.Completed, AdHoc)]
    [InlineData(ReportStatus.Completed, Scheduled)]
    [InlineData(ReportStatus.CompletedNotSubmitted, AdHoc)]
    [InlineData(ReportStatus.CompletedNotSubmitted, Scheduled)]
    [InlineData(ReportStatus.Failure, AdHoc)]
    [InlineData(ReportStatus.Failure, Scheduled)]
    [InlineData(ReportStatus.Canceled, AdHoc)]
    [InlineData(ReportStatus.Canceled, Scheduled)]
    public void StuckSince_NotPending_IsNeverStuck(ReportStatus reportStatus, bool isAdHoc)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(
            reportStatus, false, isAdHoc, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    // A report with no report status: nothing says it has not finished, so it is not flagged.
    [Theory]
    [InlineData(AdHoc)]
    [InlineData(Scheduled)]
    public void StuckSince_NoReportStatus_IsNeverStuck(bool isAdHoc)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(
            null, false, isAdHoc, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Theory]
    [InlineData(AdHoc)]
    [InlineData(Scheduled)]
    public void StuckSince_SoftDeleted_IsNeverStuck(bool isAdHoc)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(
            ReportStatus.Pending, true, isAdHoc, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    // Older rows have no value in IsDeleted, which means not deleted.
    [Fact]
    public void StuckSince_IsDeletedNotSet_CountsAsNotDeleted()
    {
        var now = PeriodEnd.AddYears(2);

        Assert.NotNull(StuckReportRule.StuckSince(
            ReportStatus.Pending, null, Scheduled, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void StuckSince_AtTheBoundary_IsStuckOnlyOnceTheThresholdHasPassed(int secondsPastThreshold, bool stuck)
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(secondsPastThreshold);

        var stuckSince = StuckReportRule.StuckSince(
            ReportStatus.Pending, false, Scheduled, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(stuck, stuckSince.HasValue);
    }

    // For an ad hoc report the boundary is on the creation date.
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void StuckSince_AdHocAtTheBoundary_IsStuckOnlyOnceTheThresholdHasPassedSinceCreation(
        int secondsPastThreshold, bool stuck)
    {
        var now = new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold + TimeSpan.FromSeconds(secondsPastThreshold);

        var stuckSince = StuckReportRule.StuckSince(
            ReportStatus.Pending, false, AdHoc, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(stuck, stuckSince.HasValue);
    }

    // The search filters on the cutoff and the stuck date is worked out per record, so both must agree on
    // every report: the dashboard count comes from the filter and the list shows the date. The expression
    // below is the date part of the filter in ReportScheduledManager.SearchAsync. Each kind of report is tried
    // either side of the moment its own date passes the threshold, and an ad hoc report also around the period
    // end, which must not matter.
    [Theory]
    [MemberData(nameof(MomentsAroundEachThreshold))]
    public void Cutoff_AgreesWithStuckSince(bool isAdHoc, DateTimeOffset now)
    {
        var cutoff = StuckReportRule.Cutoff(now, Threshold);
        var created = new DateTimeOffset(CreatedBeforePeriodEnd);

        var selectedBySearch = created < cutoff && (isAdHoc || PeriodEnd < cutoff);
        var stuckSince = StuckReportRule.StuckSince(
            ReportStatus.Pending, false, isAdHoc, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(selectedBySearch, stuckSince.HasValue);
    }

    public static TheoryData<bool, DateTimeOffset> MomentsAroundEachThreshold()
    {
        var data = new TheoryData<bool, DateTimeOffset>();
        var thresholds = new[] { new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold, PeriodEnd + Threshold };

        foreach (var isAdHoc in new[] { AdHoc, Scheduled })
        {
            foreach (var threshold in thresholds)
            {
                foreach (var seconds in new[] { -1, 0, 1 })
                {
                    data.Add(isAdHoc, threshold.AddSeconds(seconds));
                }
            }
        }

        return data;
    }

    [Fact]
    public void Cutoff_NowWithAnOffset_IsInUtc()
    {
        var now = new DateTimeOffset(2027, 4, 8, 19, 0, 0, TimeSpan.FromHours(-5));

        var cutoff = StuckReportRule.Cutoff(now, Threshold);

        Assert.Equal(TimeSpan.Zero, cutoff.Offset);
        Assert.Equal(new DateTimeOffset(2027, 4, 2, 0, 0, 0, TimeSpan.Zero), cutoff);
    }
}

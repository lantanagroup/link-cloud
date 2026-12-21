using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Shared.Application.Enums;

namespace UnitTests.Report;

/// <summary>
/// Covers <see cref="StuckReportRule"/>: which reports count as stuck, and from when.
/// </summary>
[Trait("Category", "UnitTests")]
public class StuckReportRuleTests
{
    private static readonly TimeSpan Threshold = TimeSpan.FromDays(7);
    private static readonly DateTimeOffset PeriodEnd = new(2027, 3, 31, 23, 59, 59, TimeSpan.Zero);
    private static readonly DateTime CreatedBeforePeriodEnd = new(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckDate_PeriodEndIsLater_CountsFromPeriodEnd(ScheduleStatus status)
    {
        var stuckDate = StuckReportRule.StuckDate(status, CreatedBeforePeriodEnd, PeriodEnd, Threshold);

        Assert.Equal(PeriodEnd + Threshold, stuckDate);
    }

    // A report scheduled for a period that has already ended is created after its period end.
    [Theory]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckDate_CreationIsLater_CountsFromCreation(ScheduleStatus status)
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);

        var stuckDate = StuckReportRule.StuckDate(status, created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    // LEGLINK-2045: a New report is ad hoc. It starts when it is requested and does not wait for its reporting
    // period to end, so the period end must not delay the date, whichever side of the creation date it is on.
    [Theory]
    [InlineData(2027, 3, 31)] // The period ends after the report was created.
    [InlineData(2027, 2, 28)] // The period ended before the report was created.
    public void StuckDate_New_CountsFromCreationWhateverThePeriodEnd(int endYear, int endMonth, int endDay)
    {
        var periodEnd = new DateTimeOffset(endYear, endMonth, endDay, 23, 59, 59, TimeSpan.Zero);

        var stuckDate = StuckReportRule.StuckDate(ScheduleStatus.New, CreatedBeforePeriodEnd, periodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 3, 8, 0, 0, 0, TimeSpan.Zero), stuckDate);
    }

    // The creation date comes back from the database with no kind. Reading it as local time would move the
    // stuck date by the machine's UTC offset.
    [Theory]
    [InlineData(ScheduleStatus.New, DateTimeKind.Unspecified)]
    [InlineData(ScheduleStatus.New, DateTimeKind.Local)]
    [InlineData(ScheduleStatus.New, DateTimeKind.Utc)]
    [InlineData(ScheduleStatus.EndOfPeriod, DateTimeKind.Unspecified)]
    [InlineData(ScheduleStatus.EndOfPeriod, DateTimeKind.Local)]
    [InlineData(ScheduleStatus.EndOfPeriod, DateTimeKind.Utc)]
    public void StuckDate_CreationDateOfAnyKind_IsReadAsUtc(ScheduleStatus status, DateTimeKind kind)
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, kind);

        var stuckDate = StuckReportRule.StuckDate(status, created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Fact]
    public void StuckDate_PeriodEndWithAnOffset_IsReturnedInUtc()
    {
        var periodEnd = new DateTimeOffset(2027, 3, 31, 19, 0, 0, TimeSpan.FromHours(-5));

        var stuckDate = StuckReportRule.StuckDate(
            ScheduleStatus.EndOfPeriod, CreatedBeforePeriodEnd, periodEnd, Threshold);

        Assert.Equal(TimeSpan.Zero, stuckDate.Offset);
        Assert.Equal(new DateTimeOffset(2027, 4, 8, 0, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Theory]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckSince_UnfinishedAndPastTheThreshold_ReturnsTheStuckDate(ScheduleStatus status)
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(1);

        var stuckSince = StuckReportRule.StuckSince(status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(PeriodEnd + Threshold, stuckSince);
    }

    // LEGLINK-2045: the report seen on test. Its reporting period had not ended, so the old rule did not flag it.
    [Fact]
    public void StuckSince_NewWithThePeriodStillOpen_IsStuckOnceTheThresholdHasPassedSinceCreation()
    {
        var created = new DateTime(2027, 3, 15, 12, 40, 0, DateTimeKind.Utc);
        var periodEnd = new DateTimeOffset(2027, 3, 31, 23, 59, 59, TimeSpan.Zero);
        var now = new DateTimeOffset(2027, 3, 22, 12, 40, 1, TimeSpan.Zero);

        var stuckSince = StuckReportRule.StuckSince(ScheduleStatus.New, false, created, periodEnd, Threshold, now);

        Assert.True(now < periodEnd);
        Assert.Equal(new DateTimeOffset(2027, 3, 22, 12, 40, 0, TimeSpan.Zero), stuckSince);
    }

    // A scheduled report cannot finish before its period ends, so an open period still holds it back.
    [Theory]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckSince_NotNewWithThePeriodStillOpen_IsNotStuck(ScheduleStatus status)
    {
        var now = PeriodEnd.AddDays(-1);

        Assert.True(new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold < now);
        Assert.Null(StuckReportRule.StuckSince(status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Theory]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public void StuckSince_Finished_IsNeverStuck(ScheduleStatus status)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckSince_SoftDeleted_IsNeverStuck(ScheduleStatus status)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(status, true, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    // Older rows have no value in IsDeleted, which means not deleted.
    [Fact]
    public void StuckSince_IsDeletedNotSet_CountsAsNotDeleted()
    {
        var now = PeriodEnd.AddYears(2);

        Assert.NotNull(StuckReportRule.StuckSince(
            ScheduleStatus.EndOfPeriod, null, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void StuckSince_AtTheBoundary_IsStuckOnlyOnceTheThresholdHasPassed(int secondsPastThreshold, bool stuck)
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(secondsPastThreshold);

        var stuckSince = StuckReportRule.StuckSince(
            ScheduleStatus.EndOfPeriod, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(stuck, stuckSince.HasValue);
    }

    // For a New report the boundary is on the creation date.
    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void StuckSince_NewAtTheBoundary_IsStuckOnlyOnceTheThresholdHasPassedSinceCreation(
        int secondsPastThreshold, bool stuck)
    {
        var now = new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold + TimeSpan.FromSeconds(secondsPastThreshold);

        var stuckSince = StuckReportRule.StuckSince(
            ScheduleStatus.New, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(stuck, stuckSince.HasValue);
    }

    // The search filters on the cutoff and the stuck date is worked out per record, so both must agree on
    // every report: the dashboard count comes from the filter and the list shows the date. The expression
    // below is the filter in ReportScheduledManager.SearchAsync. Each status is tried either side of the
    // moment its own date passes the threshold, and New also around the period end, which must not matter.
    [Theory]
    [MemberData(nameof(MomentsAroundEachThreshold))]
    public void Cutoff_AgreesWithStuckSince(ScheduleStatus status, DateTimeOffset now)
    {
        var cutoff = StuckReportRule.Cutoff(now, Threshold);
        var created = new DateTimeOffset(CreatedBeforePeriodEnd);

        var selectedBySearch = created < cutoff && (status == ScheduleStatus.New || PeriodEnd < cutoff);
        var stuckSince = StuckReportRule.StuckSince(
            status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(selectedBySearch, stuckSince.HasValue);
    }

    public static TheoryData<ScheduleStatus, DateTimeOffset> MomentsAroundEachThreshold()
    {
        var data = new TheoryData<ScheduleStatus, DateTimeOffset>();
        var thresholds = new[] { new DateTimeOffset(CreatedBeforePeriodEnd) + Threshold, PeriodEnd + Threshold };

        foreach (var status in new[] { ScheduleStatus.New, ScheduleStatus.Scheduled, ScheduleStatus.EndOfPeriod })
        {
            foreach (var threshold in thresholds)
            {
                foreach (var seconds in new[] { -1, 0, 1 })
                {
                    data.Add(status, threshold.AddSeconds(seconds));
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

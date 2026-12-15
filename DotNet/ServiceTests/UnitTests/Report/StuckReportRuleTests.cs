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

    [Fact]
    public void StuckDate_PeriodEndIsLater_CountsFromPeriodEnd()
    {
        var stuckDate = StuckReportRule.StuckDate(CreatedBeforePeriodEnd, PeriodEnd, Threshold);

        Assert.Equal(PeriodEnd + Threshold, stuckDate);
    }

    // An ad hoc report for a past period is created after its period ended.
    [Fact]
    public void StuckDate_CreationIsLater_CountsFromCreation()
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, DateTimeKind.Utc);

        var stuckDate = StuckReportRule.StuckDate(created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    // The creation date comes back from the database with no kind. Reading it as local time would move the
    // stuck date by the machine's UTC offset.
    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Utc)]
    public void StuckDate_CreationDateOfAnyKind_IsReadAsUtc(DateTimeKind kind)
    {
        var created = new DateTime(2027, 5, 10, 8, 0, 0, kind);

        var stuckDate = StuckReportRule.StuckDate(created, PeriodEnd, Threshold);

        Assert.Equal(new DateTimeOffset(2027, 5, 17, 8, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Fact]
    public void StuckDate_PeriodEndWithAnOffset_IsReturnedInUtc()
    {
        var periodEnd = new DateTimeOffset(2027, 3, 31, 19, 0, 0, TimeSpan.FromHours(-5));

        var stuckDate = StuckReportRule.StuckDate(CreatedBeforePeriodEnd, periodEnd, Threshold);

        Assert.Equal(TimeSpan.Zero, stuckDate.Offset);
        Assert.Equal(new DateTimeOffset(2027, 4, 8, 0, 0, 0, TimeSpan.Zero), stuckDate);
    }

    [Theory]
    [InlineData(ScheduleStatus.New)]
    [InlineData(ScheduleStatus.Scheduled)]
    [InlineData(ScheduleStatus.EndOfPeriod)]
    public void StuckSince_UnfinishedAndPastTheThreshold_ReturnsTheStuckDate(ScheduleStatus status)
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(1);

        var stuckSince = StuckReportRule.StuckSince(status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(PeriodEnd + Threshold, stuckSince);
    }

    [Theory]
    [InlineData(ScheduleStatus.Submitted)]
    [InlineData(ScheduleStatus.CompletedNotSubmitted)]
    public void StuckSince_Finished_IsNeverStuck(ScheduleStatus status)
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(status, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
    }

    [Fact]
    public void StuckSince_SoftDeleted_IsNeverStuck()
    {
        var now = PeriodEnd.AddYears(2);

        Assert.Null(StuckReportRule.StuckSince(
            ScheduleStatus.EndOfPeriod, true, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now));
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

    // The search filters on the cutoff and the stuck date is worked out per record, so both must agree on
    // every report: before the cutoff means stuck, on or after it means not.
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Cutoff_AgreesWithStuckSince(int secondsPastThreshold)
    {
        var now = PeriodEnd + Threshold + TimeSpan.FromSeconds(secondsPastThreshold);
        var cutoff = StuckReportRule.Cutoff(now, Threshold);

        var selectedBySearch = PeriodEnd < cutoff && new DateTimeOffset(CreatedBeforePeriodEnd) < cutoff;
        var stuckSince = StuckReportRule.StuckSince(
            ScheduleStatus.EndOfPeriod, false, CreatedBeforePeriodEnd, PeriodEnd, Threshold, now);

        Assert.Equal(selectedBySearch, stuckSince.HasValue);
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

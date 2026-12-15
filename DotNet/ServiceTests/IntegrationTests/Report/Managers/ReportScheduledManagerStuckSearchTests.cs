using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// Covers the stuck-report filter of the report search (LEGLINK-1530) on real SQL Server: which statuses count,
/// soft-deleted reports, and the strict cutoff on both dates.
/// </summary>
/// <remarks>
/// These run on SQL Server and not on the SQLite fixture the other report search tests use, because the filter
/// compares the reporting period end, a date with an offset, in the database, and SQLite cannot do that. The
/// fixture's database is shared by the whole collection, so each test works in a facility of its own.
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportScheduledManagerStuckSearchTests
{
    private readonly IServiceScopeFactory _scopeFactory;

    public ReportScheduledManagerStuckSearchTests(ReportSqlServerIntegrationTestFixture fixture)
    {
        _scopeFactory = fixture.ScopeFactory;
    }

    // The cutoff the search is given: "now" minus the threshold. Both dates of a stuck report fall before it.
    private static readonly DateTimeOffset StuckCutoff = new(2027, 4, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SearchAsync_Stuck_ReturnsOnlyUnfinishedReportsThatAreNotDeleted()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        var created = CreateDatedReport(facilityId, ScheduleStatus.New, old, old);
        var scheduled = CreateDatedReport(facilityId, ScheduleStatus.Scheduled, old, old);
        var endOfPeriod = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old);
        var deletedFlagNotSet = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old, isDeleted: null);
        var submitted = CreateDatedReport(facilityId, ScheduleStatus.Submitted, old, old);
        var bypassed = CreateDatedReport(facilityId, ScheduleStatus.CompletedNotSubmitted, old, old);
        var deleted = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old, isDeleted: true);
        await SeedAsync(context, created, scheduled, endOfPeriod, deletedFlagNotSet, submitted, bypassed, deleted);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(
            new[] { created.Id, scheduled.Id, endOfPeriod.Id, deletedFlagNotSet.Id }.Order(),
            stuck.Order());
    }

    /// <summary>
    /// A deleted report has started its retention clock, so it is not stuck even when deleted reports are
    /// asked for.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_LeavesOutDeletedReportsEvenWhenTheyAreIncluded()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        var stuckReport = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old);
        var deleted = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old, isDeleted: true);
        await SeedAsync(context, stuckReport, deleted);

        var stuck = await SearchStuckAsync(sut, facilityId, includeDeleted: true);

        Assert.Equal(stuckReport.Id, Assert.Single(stuck));
    }

    /// <summary>
    /// The threshold runs from the later of the two dates, so a report is stuck only when both are before the
    /// cutoff, and a date exactly on the cutoff is not before it.
    /// </summary>
    [Theory]
    [InlineData(-1, -1, true)]
    [InlineData(0, -1, false)]
    [InlineData(1, -1, false)]
    [InlineData(-1, 0, false)]
    [InlineData(-1, 1, false)]
    public async Task SearchAsync_Stuck_NeedsBothDatesBeforeTheCutoff(int periodEndSeconds,
                                                                      int createdSeconds,
                                                                      bool expectedStuck)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateDatedReport(facilityId,
                                       ScheduleStatus.EndOfPeriod,
                                       StuckCutoff.AddSeconds(periodEndSeconds),
                                       StuckCutoff.AddSeconds(createdSeconds));
        await SeedAsync(context, report);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(expectedStuck, stuck.Contains(report.Id));
    }

    /// <summary>
    /// A reporting period end stored with an offset is compared as the instant it is, not by its clock time.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_ComparesThePeriodEndAsAnInstant()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);

        // 09:00 at UTC-5 is 14:00 UTC, two hours after the 12:00 UTC cutoff, although its clock time is earlier.
        var afterCutoff = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
            new DateTimeOffset(2027, 4, 13, 9, 0, 0, TimeSpan.FromHours(-5)), old);

        // 13:00 at UTC+5 is 08:00 UTC, four hours before the cutoff, although its clock time is later.
        var beforeCutoff = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
            new DateTimeOffset(2027, 4, 13, 13, 0, 0, TimeSpan.FromHours(5)), old);
        await SeedAsync(context, afterCutoff, beforeCutoff);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(beforeCutoff.Id, Assert.Single(stuck));
    }

    [Fact]
    public async Task SearchAsync_Stuck_CombinesWithTheOtherFilters()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        var scheduled = CreateDatedReport(facilityId, ScheduleStatus.Scheduled, old, old);
        var endOfPeriod = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old);
        await SeedAsync(context, scheduled, endOfPeriod);

        var page = await sut.SearchAsync(facilityId, null, null, null, null,
            statuses: [ScheduleStatus.Scheduled], endOfReportPeriodJobHasRun: null,
            includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 1, pageNumber: 1,
            stuckBefore: StuckCutoff);

        Assert.Equal(scheduled.Id, Assert.Single(page.Records).Id);
        Assert.Equal(1, page.Metadata.TotalCount);
    }

    /// <summary>
    /// The dashboard asks for one record and reads the total, so the total must count every stuck report.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_TotalCountsEveryStuckReportWhateverThePageSize()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        await SeedAsync(context,
            CreateDatedReport(facilityId, ScheduleStatus.New, old, old),
            CreateDatedReport(facilityId, ScheduleStatus.Scheduled, old, old),
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old),
            CreateDatedReport(facilityId, ScheduleStatus.Submitted, old, old));

        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 1, pageNumber: 1,
            stuckBefore: StuckCutoff);

        Assert.Single(page.Records);
        Assert.Equal(3, page.Metadata.TotalCount);
    }

    private static async Task<List<Guid>> SearchStuckAsync(ReportScheduledManager sut,
                                                           string facilityId,
                                                           bool includeDeleted = false)
    {
        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: includeDeleted, sortBy: null, sortOrder: null, pageSize: 100, pageNumber: 1,
            stuckBefore: StuckCutoff);

        return page.Records.Select(r => r.Id).ToList();
    }

    private static ReportSchedule CreateDatedReport(string facilityId,
                                                    ScheduleStatus status,
                                                    DateTimeOffset periodEnd,
                                                    DateTimeOffset created,
                                                    bool? isDeleted = false)
    {
        return new ReportSchedule
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            Status = status,
            IsDeleted = isDeleted,
            ReportStartDate = periodEnd.AddDays(-30),
            ReportEndDate = periodEnd,
            CreateDate = created.UtcDateTime,
            ModifyDate = null
        };
    }

    // The search only reads report schedules, so the scheduler and the population manager are never called.
    private static ReportScheduledManager CreateManager(ReportDbContext context) =>
        new(context,
            NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(),
            Mock.Of<IReportPopulationManager>());

    private static async Task SeedAsync(ReportDbContext context, params ReportSchedule[] reports)
    {
        await context.ReportSchedule.AddRangeAsync(reports);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }
}

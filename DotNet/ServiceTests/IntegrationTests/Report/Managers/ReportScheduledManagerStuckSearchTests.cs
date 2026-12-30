using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// Covers the stuck-report filter of the report search (LEGLINK-1530) on real SQL Server: which statuses count,
/// soft-deleted reports, the strict cutoff on both dates, and the ad hoc report, which is held to its
/// creation date alone (LEGLINK-2045).
/// </summary>
/// <remarks>
/// <para>
/// The filter reads the report status and whether the report is ad hoc (LEGLINK-1236), not the older schedule
/// status. <see cref="CreateDatedReport"/> still takes the older status, because every report has one, and
/// fills in the report status, the end-of-period flag and the ad hoc type the way the services would for a
/// report in that state. The tests at the end set the two against each other.
/// </para>
/// <para>
/// These run on SQL Server and not on the SQLite fixture the other report search tests use, because the filter
/// compares the reporting period end, a date with an offset, in the database, and SQLite cannot do that. The
/// fixture's database is shared by the whole collection, so each test works in a facility of its own.
/// </para>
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

    // The cutoff the search is given: "now" minus the threshold. The creation date of a stuck report falls
    // before it, and so does its reporting period end unless the report is New.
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
    /// For a report that is not New the threshold runs from the later of the two dates, so it is stuck only
    /// when both are before the cutoff, and a date exactly on the cutoff is not before it.
    /// </summary>
    [Theory]
    [InlineData(ScheduleStatus.EndOfPeriod, -1, -1, true)]
    [InlineData(ScheduleStatus.EndOfPeriod, 0, -1, false)]
    [InlineData(ScheduleStatus.EndOfPeriod, 1, -1, false)]
    [InlineData(ScheduleStatus.EndOfPeriod, -1, 0, false)]
    [InlineData(ScheduleStatus.EndOfPeriod, -1, 1, false)]
    [InlineData(ScheduleStatus.Scheduled, -1, -1, true)]
    [InlineData(ScheduleStatus.Scheduled, 0, -1, false)]
    [InlineData(ScheduleStatus.Scheduled, 1, -1, false)]
    [InlineData(ScheduleStatus.Scheduled, -1, 0, false)]
    [InlineData(ScheduleStatus.Scheduled, -1, 1, false)]
    public async Task SearchAsync_Stuck_NotNew_NeedsBothDatesBeforeTheCutoff(ScheduleStatus status,
                                                                             int periodEndSeconds,
                                                                             int createdSeconds,
                                                                             bool expectedStuck)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateDatedReport(facilityId,
                                       status,
                                       StuckCutoff.AddSeconds(periodEndSeconds),
                                       StuckCutoff.AddSeconds(createdSeconds));
        await SeedAsync(context, report);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(expectedStuck, stuck.Contains(report.Id));
    }

    /// <summary>
    /// LEGLINK-2045: a New report is ad hoc and does not wait for its reporting period to end, so only its
    /// creation date is held to the cutoff. The period end may be on it, after it, or far in the future.
    /// </summary>
    [Theory]
    [InlineData(-1, -1, true)]
    [InlineData(0, -1, true)]
    [InlineData(1, -1, true)]
    [InlineData(2_592_000, -1, true)] // The period ends thirty days after the cutoff.
    [InlineData(-1, 0, false)]
    [InlineData(-1, 1, false)]
    [InlineData(2_592_000, 0, false)]
    [InlineData(2_592_000, 1, false)]
    public async Task SearchAsync_Stuck_New_NeedsOnlyTheCreationDateBeforeTheCutoff(int periodEndSeconds,
                                                                                    int createdSeconds,
                                                                                    bool expectedStuck)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var report = CreateDatedReport(facilityId,
                                       ScheduleStatus.New,
                                       StuckCutoff.AddSeconds(periodEndSeconds),
                                       StuckCutoff.AddSeconds(createdSeconds));
        await SeedAsync(context, report);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(expectedStuck, stuck.Contains(report.Id));
    }

    /// <summary>
    /// LEGLINK-2045: an open reporting period lets a New report through but still holds back the others, and
    /// it does not let through a New report that has finished or been deleted.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_WithThePeriodStillOpen_ReturnsOnlyTheUnfinishedNewReport()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var created = StuckCutoff.AddDays(-1);
        var openPeriodEnd = StuckCutoff.AddDays(30);
        var adHoc = CreateDatedReport(facilityId, ScheduleStatus.New, openPeriodEnd, created);
        var adHocDeleted = CreateDatedReport(facilityId, ScheduleStatus.New, openPeriodEnd, created, isDeleted: true);
        var scheduled = CreateDatedReport(facilityId, ScheduleStatus.Scheduled, openPeriodEnd, created);
        var endOfPeriod = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, openPeriodEnd, created);
        var submitted = CreateDatedReport(facilityId, ScheduleStatus.Submitted, openPeriodEnd, created);
        var bypassed = CreateDatedReport(facilityId, ScheduleStatus.CompletedNotSubmitted, openPeriodEnd, created);
        await SeedAsync(context, adHoc, adHocDeleted, scheduled, endOfPeriod, submitted, bypassed);

        var stuck = await SearchStuckAsync(sut, facilityId, includeDeleted: true);

        Assert.Equal(adHoc.Id, Assert.Single(stuck));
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

    /// <summary>
    /// LEGLINK-1945: sorting by Stuck Since orders the list by the date the column shows, which is the date
    /// <see cref="StuckReportRule.StuckDate"/> gives, whatever mix of statuses and dates the reports have.
    /// </summary>
    [Theory]
    [InlineData(SortOrder.Ascending)]
    [InlineData(SortOrder.Descending)]
    public async Task SearchAsync_Stuck_SortedByStuckSince_OrdersByTheDateEachReportBecameStuck(SortOrder sortOrder)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var day = new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var reports = new[]
        {
            // New: the creation date counts, although the period ends later or has not ended at all.
            CreateDatedReport(facilityId, ScheduleStatus.New, StuckCutoff.AddDays(30), day.AddDays(1)),
            CreateDatedReport(facilityId, ScheduleStatus.New, day.AddDays(9), day.AddDays(3)),

            // Not New: the later of the two dates counts, whichever it is.
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, day.AddDays(2), day.AddDays(8)),
            CreateDatedReport(facilityId, ScheduleStatus.Scheduled, day.AddDays(6), day.AddDays(-20)),

            // Period ends with an offset are ordered as the instants they are: 09:00 at UTC-5 is 14:00 UTC,
            // after 13:00 at UTC+5, which is 08:00 UTC, although its clock time is earlier.
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
                new DateTimeOffset(2027, 3, 5, 9, 0, 0, TimeSpan.FromHours(-5)), day.AddDays(-20)),
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
                new DateTimeOffset(2027, 3, 5, 13, 0, 0, TimeSpan.FromHours(5)), day.AddDays(-20)),

            // Created at 12:00 UTC with a period end of 10:00 at UTC-5, which is 15:00 UTC: the period end is
            // the later of the two, although its clock time is earlier. The report after it sits between the
            // two instants, so taking the creation date here would put this report on the wrong side of it.
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
                new DateTimeOffset(2027, 3, 12, 10, 0, 0, TimeSpan.FromHours(-5)),
                new DateTimeOffset(2027, 3, 12, 12, 0, 0, TimeSpan.Zero)),
            CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod,
                new DateTimeOffset(2027, 3, 12, 13, 30, 0, TimeSpan.Zero), day.AddDays(-20))
        };
        await SeedAsync(context, reports);

        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: "StuckSince", sortOrder: sortOrder, pageSize: 100, pageNumber: 1,
            stuckBefore: StuckCutoff);

        var threshold = TimeSpan.FromDays(7);
        DateTimeOffset StuckDate(ReportSchedule r) =>
            StuckReportRule.StuckDate(r.AdHocType.HasValue, r.CreateDate, r.ReportEndDate, threshold);
        var expected = sortOrder == SortOrder.Descending
            ? reports.OrderByDescending(StuckDate)
            : reports.OrderBy(StuckDate);

        Assert.Equal(reports.Length, reports.Select(StuckDate).Distinct().Count());
        Assert.Equal(expected.Select(r => r.Id), page.Records.Select(r => r.Id));
    }

    /// <summary>
    /// LEGLINK-1945: reports of one schedule share a reporting period end, so they tie on the stuck date. The
    /// order among them is fixed, so paging through the list shows every report once, and the descending list
    /// is the ascending one reversed.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_SortedByStuckSince_PagesThroughReportsStuckOnTheSameDate()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        var reports = Enumerable.Range(0, 5)
            .Select(_ => CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, old, old))
            .ToArray();
        await SeedAsync(context, reports);

        async Task<List<Guid>> AllPagesAsync(SortOrder sortOrder)
        {
            var ids = new List<Guid>();
            for (var pageNumber = 1; pageNumber <= 3; pageNumber++)
            {
                var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
                    includeDeleted: false, sortBy: "StuckSince", sortOrder: sortOrder, pageSize: 2,
                    pageNumber: pageNumber, stuckBefore: StuckCutoff);
                ids.AddRange(page.Records.Select(r => r.Id));
            }

            return ids;
        }

        var ascending = await AllPagesAsync(SortOrder.Ascending);
        var descending = await AllPagesAsync(SortOrder.Descending);

        Assert.Equal(reports.Select(r => r.Id).Order(), ascending.Order());
        Assert.Equal(ascending.AsEnumerable().Reverse(), descending);
    }

    /// <summary>
    /// LEGLINK-1236: the filter reads the report status. The older schedule status is not read, so it can say
    /// anything: a report it calls finished is stuck while its report status is Pending, and a report it calls
    /// unfinished is not stuck once its report status says it finished, failed or was aborted. A report with no
    /// report status is not stuck.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_DecidesOnTheReportStatus_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var old = StuckCutoff.AddDays(-30);
        ReportSchedule With(ScheduleStatus olderStatus, LifecycleReportStatus? reportStatus)
        {
            var report = CreateDatedReport(facilityId, olderStatus, old, old);
            report.ReportStatus = reportStatus;
            return report;
        }

        var pendingThoughSubmitted = With(ScheduleStatus.Submitted, LifecycleReportStatus.Pending);
        var pendingThoughBypassed = With(ScheduleStatus.CompletedNotSubmitted, LifecycleReportStatus.Pending);
        var failed = With(ScheduleStatus.EndOfPeriod, LifecycleReportStatus.Failure);
        var completed = With(ScheduleStatus.EndOfPeriod, LifecycleReportStatus.Completed);
        var notSubmitted = With(ScheduleStatus.New, LifecycleReportStatus.CompletedNotSubmitted);
        var canceled = With(ScheduleStatus.EndOfPeriod, LifecycleReportStatus.Canceled);
        var noStatus = With(ScheduleStatus.EndOfPeriod, null);
        await SeedAsync(context, pendingThoughSubmitted, pendingThoughBypassed, failed, completed, notSubmitted,
            canceled, noStatus);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(new[] { pendingThoughSubmitted.Id, pendingThoughBypassed.Id }.Order(), stuck.Order());
    }

    /// <summary>
    /// LEGLINK-1236: whether the period end is waited for depends on the report being ad hoc, which is its ad hoc
    /// type, not the older status New.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_TakesAdHocFromTheAdHocType_NotFromTheOlderStatus()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var created = StuckCutoff.AddDays(-1);
        var openPeriodEnd = StuckCutoff.AddDays(30);

        // Ad hoc by its type, whatever the older status: the open period does not hold it back.
        var adHocCalledEndOfPeriod = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, openPeriodEnd, created);
        adHocCalledEndOfPeriod.AdHocType = AdHocType.Census;

        // Not ad hoc by its type, although the older status is New: it waits for its period to end.
        var scheduledCalledNew = CreateDatedReport(facilityId, ScheduleStatus.New, openPeriodEnd, created);
        scheduledCalledNew.AdHocType = null;
        await SeedAsync(context, adHocCalledEndOfPeriod, scheduledCalledNew);

        var stuck = await SearchStuckAsync(sut, facilityId);

        Assert.Equal(adHocCalledEndOfPeriod.Id, Assert.Single(stuck));
    }

    /// <summary>
    /// The dashboard count comes from the filter and the list shows the date worked out for each record, so
    /// the two must agree: the stuck search returns exactly the reports for which
    /// <see cref="StuckReportRule.StuckSince"/> gives a date.
    /// </summary>
    [Fact]
    public async Task SearchAsync_Stuck_ReturnsExactlyTheReportsStuckSinceGivesADateFor()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = CreateManager(context);

        var facilityId = Guid.NewGuid().ToString();
        var threshold = TimeSpan.FromDays(7);
        var now = StuckCutoff + threshold;
        var before = StuckCutoff.AddDays(-30);
        var after = StuckCutoff.AddDays(30);

        var reports = new List<ReportSchedule>();
        foreach (var reportStatus in new LifecycleReportStatus?[]
                 {
                     null, LifecycleReportStatus.Pending, LifecycleReportStatus.Completed,
                     LifecycleReportStatus.CompletedNotSubmitted, LifecycleReportStatus.Failure,
                     LifecycleReportStatus.Canceled
                 })
        foreach (var adHocType in new AdHocType?[] { null, AdHocType.Manual })
        foreach (var isDeleted in new bool?[] { null, false, true })
        foreach (var periodEnd in new[] { before, after })
        foreach (var created in new[] { before, after })
        {
            var report = CreateDatedReport(facilityId, ScheduleStatus.EndOfPeriod, periodEnd, created, isDeleted);
            report.ReportStatus = reportStatus;
            report.AdHocType = adHocType;
            reports.Add(report);
        }

        await SeedAsync(context, reports.ToArray());

        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: true, sortBy: null, sortOrder: null, pageSize: 100, pageNumber: 1,
            stuckBefore: StuckReportRule.Cutoff(now, threshold));

        var expected = reports
            .Where(r => StuckReportRule.StuckSince(
                r.ReportStatus, r.IsDeleted, r.AdHocType.HasValue, r.CreateDate, r.ReportEndDate, threshold, now).HasValue)
            .Select(r => r.Id)
            .ToList();

        // Pending, not deleted (flag not set or false), and either ad hoc with an old creation date, whatever the
        // period end, or scheduled with both dates old.
        Assert.Equal(6, expected.Count);
        Assert.Equal(expected.Count, page.Metadata.TotalCount);
        Assert.Equal(expected.Order(), page.Records.Select(r => r.Id).Order());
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
            // What a report in that state has in the fields the stuck filter reads: only an ad hoc report is
            // created New, and a report is Pending until it finishes.
            AdHocType = status == ScheduleStatus.New ? AdHocType.Manual : null,
            EndOfReportPeriodJobHasRun = status != ScheduleStatus.Scheduled,
            ReportStatus = status switch
            {
                ScheduleStatus.Submitted => LifecycleReportStatus.Completed,
                ScheduleStatus.CompletedNotSubmitted => LifecycleReportStatus.CompletedNotSubmitted,
                _ => LifecycleReportStatus.Pending
            },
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

using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// The report activity counts on real SQL Server (LEGLINK-1236). The counts group by the report status, which
/// is stored as text and can be missing, so this checks the grouping where that conversion applies; the unit
/// tests run on SQLite, which stores it as a number.
/// </summary>
/// <remarks>
/// The fixture's database is shared by the whole collection, so the test counts one facility of its own.
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportActivityCountsTests
{
    private static readonly DateTime UtcNow = new(2027, 4, 13, 12, 0, 0, DateTimeKind.Utc);

    private readonly IServiceScopeFactory _scopeFactory;

    public ReportActivityCountsTests(ReportSqlServerIntegrationTestFixture fixture)
    {
        _scopeFactory = fixture.ScopeFactory;
    }

    [Fact]
    public async Task GetActivityCountsAsync_CountsByTheReportStatus_WhateverTheOlderStatusSays()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = new ReportScheduledManager(context,
            NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(),
            Mock.Of<IReportPopulationManager>());

        var facilityId = Guid.NewGuid().ToString();
        var day = new DateTime(2027, 4, 1, 0, 0, 0, DateTimeKind.Utc);
        await context.ReportSchedule.AddRangeAsync(
            // In flight, although the older status says both have finished.
            Report(facilityId, LifecycleReportStatus.Pending, ScheduleStatus.Submitted, day.AddDays(3)),
            Report(facilityId, LifecycleReportStatus.Pending, ScheduleStatus.CompletedNotSubmitted, day.AddDays(2)),
            // Finished, although the older status says none of them has.
            Report(facilityId, LifecycleReportStatus.Completed, ScheduleStatus.EndOfPeriod, day.AddDays(1)),
            Report(facilityId, LifecycleReportStatus.CompletedNotSubmitted, ScheduleStatus.New, day),
            Report(facilityId, LifecycleReportStatus.Failure, ScheduleStatus.EndOfPeriod, day.AddDays(-5)),
            Report(facilityId, LifecycleReportStatus.Failure, ScheduleStatus.Scheduled, day.AddDays(-6)),
            Report(facilityId, LifecycleReportStatus.Failure, ScheduleStatus.New, day.AddDays(-7)),
            // In none of the four counts.
            Report(facilityId, null, ScheduleStatus.EndOfPeriod, day.AddDays(-8)),
            Report(facilityId, LifecycleReportStatus.Canceled, ScheduleStatus.EndOfPeriod, day.AddDays(-9)),
            // Soft-deleted: not counted at all.
            Report(facilityId, LifecycleReportStatus.Pending, ScheduleStatus.EndOfPeriod, day.AddDays(-10), isDeleted: true),
            // Another facility.
            Report(Guid.NewGuid().ToString(), LifecycleReportStatus.Pending, ScheduleStatus.EndOfPeriod, day.AddDays(-20)));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var counts = await sut.GetActivityCountsAsync(7, UtcNow, [facilityId], null);

        Assert.Equal(2, counts.InFlight);
        Assert.Equal(1, counts.Submitted);
        Assert.Equal(1, counts.NotSubmitted);
        Assert.Equal(3, counts.Failed);
        Assert.Equal(day.AddDays(2), counts.OldestInFlightUtc);
    }

    private static ReportSchedule Report(string facilityId,
                                         LifecycleReportStatus? reportStatus,
                                         ScheduleStatus olderStatus,
                                         DateTime created,
                                         bool? isDeleted = false)
    {
        return new ReportSchedule
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            ReportStatus = reportStatus,
            Status = olderStatus,
            IsDeleted = isDeleted,
            ReportStartDate = new DateTimeOffset(created).AddDays(-30),
            ReportEndDate = new DateTimeOffset(created),
            CreateDate = created,
            ModifyDate = null
        };
    }
}

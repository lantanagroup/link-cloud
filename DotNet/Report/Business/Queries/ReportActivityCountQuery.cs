using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using Microsoft.EntityFrameworkCore;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

namespace LantanaGroup.Link.Report.Business.Queries;

/// <summary>
/// Database-side schedule aggregates. Callers pass an already-filtered query.
/// </summary>
/// <remarks>
/// Counted by the report status, not the older schedule status: Pending is in flight, Completed is submitted,
/// CompletedNotSubmitted is not submitted and Failure is failed. A report with no report status, or one that is
/// Canceled, is in none of the four counts.
/// </remarks>
public static class ReportActivityCountQuery
{

    public static async Task<ReportActivityCounts> ExecuteAsync(
        IQueryable<ReportSchedule> schedules,
        int days,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(utcNow);
        var windowStart = today.AddDays(1 - days).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var windowEnd = today.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var statusRows = await schedules
            .GroupBy(schedule => schedule.ReportStatus)
            .Select(group => new StatusRow(group.Key, group.Count()))
            .ToListAsync(cancellationToken);

        long inFlight = 0;
        long submitted = 0;
        long notSubmitted = 0;
        long failed = 0;
        foreach (var row in statusRows)
        {
            switch (row.Status)
            {
                case LifecycleReportStatus.Pending:
                    inFlight += row.Count;
                    break;
                case LifecycleReportStatus.Completed:
                    submitted += row.Count;
                    break;
                case LifecycleReportStatus.CompletedNotSubmitted:
                    notSubmitted += row.Count;
                    break;
                case LifecycleReportStatus.Failure:
                    failed += row.Count;
                    break;
                // No report status, or Canceled: in none of the counts.
            }
        }

        var oldest = await schedules
            .Where(schedule => schedule.ReportStatus == LifecycleReportStatus.Pending)
            .MinAsync(schedule => (DateTime?)schedule.CreateDate, cancellationToken);

        var dayRows = await schedules
            .Where(schedule => schedule.CreateDate >= windowStart && schedule.CreateDate < windowEnd)
            .GroupBy(schedule => new { schedule.CreateDate.Year, schedule.CreateDate.Month, schedule.CreateDate.Day })
            .Select(group => new DayRow(group.Key.Year, group.Key.Month, group.Key.Day, group.Count()))
            .ToListAsync(cancellationToken);

        var byDay = dayRows.ToDictionary(
            row => new DateOnly(row.Year, row.Month, row.Day),
            row => row.Count);

        var created = new List<ReportDayCount>(days);
        for (var offset = 0; offset < days; offset++)
        {
            var day = today.AddDays(offset - (days - 1));
            created.Add(new ReportDayCount
            {
                Day = day.ToString("yyyy-MM-dd"),
                Count = byDay.GetValueOrDefault(day)
            });
        }

        return new ReportActivityCounts
        {
            InFlight = inFlight,
            Submitted = submitted,
            NotSubmitted = notSubmitted,
            Failed = failed,
            OldestInFlightUtc = oldest is DateTime value
                ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
                : null,
            CreatedPerDay = created
        };
    }

    public static IQueryable<ReportSchedule> Apply(
        IQueryable<ReportSchedule> schedules,
        IReadOnlyCollection<string>? includeFacilityIds,
        IReadOnlyCollection<string>? excludeFacilityIds)
    {
        var query = schedules.Where(schedule => !schedule.IsDeleted.HasValue || schedule.IsDeleted == false);
        if (includeFacilityIds is not null)
            query = query.Where(schedule => includeFacilityIds.Contains(schedule.FacilityId));
        if (excludeFacilityIds is not null)
            query = query.Where(schedule => !excludeFacilityIds.Contains(schedule.FacilityId));
        return query;
    }

    private sealed record StatusRow(LifecycleReportStatus? Status, int Count);
    private sealed record DayRow(int Year, int Month, int Day, int Count);
}

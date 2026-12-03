using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Report.Domain;

internal static class ReportScheduleStatusRollup
{
    public static async Task RefreshAsync(ReportDbContext dbContext, Guid[] scheduleIds, CancellationToken cancellationToken)
    {
        var rollups = await dbContext.ReportSchedule
            .Where(schedule => scheduleIds.Contains(schedule.Id) && schedule.ReportStatus != ReportStatus.Canceled)
            .Select(schedule => new
            {
                schedule.Id,
                Status = schedule.ReportEntries.Any(entry => entry.PatientReportingStatus == PatientReportingStatus.Failed)
                    ? ReportStatus.Failure
                    : !schedule.ReportEntries.Any()
                        ? ReportStatus.Pending
                        : schedule.ReportEntries.All(entry => entry.PatientReportingStatus == PatientReportingStatus.Submitted)
                            ? ReportStatus.Completed
                            : schedule.ReportEntries.All(entry => entry.PatientReportingStatus == PatientReportingStatus.NotSubmitted)
                                ? ReportStatus.CompletedNotSubmitted
                                : ReportStatus.Pending
            })
            .ToListAsync(cancellationToken);

        // Bind each computed status as a property value so EF applies the enum-to-string converter.
        foreach (var group in rollups.GroupBy(rollup => rollup.Status))
        {
            var status = group.Key;
            var matchingScheduleIds = group.Select(rollup => rollup.Id).ToArray();
            await dbContext.ReportSchedule
                .Where(schedule => matchingScheduleIds.Contains(schedule.Id) &&
                    schedule.ReportStatus != ReportStatus.Canceled && schedule.ReportStatus != status)
                .ExecuteUpdateAsync(setters => setters.SetProperty(schedule => schedule.ReportStatus, status), cancellationToken);
        }
    }
}

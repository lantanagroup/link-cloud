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
                // Wait for the reporting period to close and for every patient to reach a known terminal status.
                // An empty schedule stays pending because there are no patient outcomes to roll up.
                Status = !schedule.EndOfReportPeriodJobHasRun || !schedule.ReportEntries.Any() ||
                    schedule.ReportEntries.Any(entry => !entry.PatientReportingStatus.HasValue ||
                        !ReportEntryTerminalStatuses.PatientReporting.Contains(entry.PatientReportingStatus.Value))
                    ? ReportStatus.Pending
                    // A patient failure affects the report lifecycle only after all patients finish.
                    : schedule.ReportEntries.Any(entry => entry.PatientReportingStatus == PatientReportingStatus.Failed)
                        ? ReportStatus.Failure
                        // NotReportable is valid in either mode. Other patients must match the schedule's
                        // submission setting: Submitted when enabled, NotSubmitted when disabled.
                        : schedule.ReportEntries.Any(entry => entry.PatientReportingStatus != PatientReportingStatus.NotReportable &&
                            (schedule.EnableSubmission && entry.PatientReportingStatus != PatientReportingStatus.Submitted ||
                             !schedule.EnableSubmission && entry.PatientReportingStatus != PatientReportingStatus.NotSubmitted))
                            ? ReportStatus.Pending
                            : schedule.EnableSubmission ? ReportStatus.Completed : ReportStatus.CompletedNotSubmitted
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

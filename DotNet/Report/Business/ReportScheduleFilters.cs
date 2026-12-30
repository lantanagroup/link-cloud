using System.Linq.Expressions;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// Report schedule filters that have to run in the database. They say the same as
/// <see cref="LantanaGroup.Link.Shared.Application.Extensions.ReportStatusRules"/>, written out as expressions
/// because a call to those rules cannot be translated to SQL.
/// </summary>
internal static class ReportScheduleFilters
{
    /// <summary>
    /// The facility's reports that are in progress: report status Pending with the end-of-period job run. These
    /// are the reports that block deleting the facility. A report still inside its reporting period, a finished
    /// report and a report with no report status are not in progress.
    /// </summary>
    public static Expression<Func<ReportSchedule, bool>> InProgressForFacility(string facilityId, bool includeDeleted) =>
        schedule => schedule.FacilityId == facilityId &&
                    schedule.ReportStatus == ReportStatus.Pending &&
                    schedule.EndOfReportPeriodJobHasRun &&
                    (includeDeleted || !schedule.IsDeleted.HasValue || schedule.IsDeleted == false);
}

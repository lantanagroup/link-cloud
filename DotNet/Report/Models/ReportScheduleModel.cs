using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

namespace LantanaGroup.Link.Report.Models;

public class ReportScheduleModel
{
    public Guid Id { get; set; }
    public DateTime CreateDate { get; set; }
    public DateTime? ModifyDate { get; set; }
    public string FacilityId { get; set; } = string.Empty;
    public DateTimeOffset ReportStartDate { get; set; }
    public DateTimeOffset ReportEndDate { get; set; }
    public DateTime? SubmitReportDateTime { get; set; }
    public bool EnableSubmission { get; set; } = true;
    public bool EndOfReportPeriodJobHasRun { get; set; } = false;
    public AdHocType? AdHocType { get; set; }
    public Frequency Frequency { get; set; }
    public string? PayloadRootUri { get; set; }

    /// <summary>
    /// The NHSN org id the report submits under, fixed at creation. Null for schedules created before it
    /// was stored.
    /// </summary>
    public string? NhsnOrgId { get; set; }
    public ScheduleStatus Status { get; set; } = ScheduleStatus.New;
    public LifecycleReportStatus? ReportStatus { get; set; }

    /// <summary>
    /// How many of the report's patients are in the Failed reporting status. Filled only by the schedule
    /// search; null everywhere else, which means "not counted", not "none failed".
    /// </summary>
    public int? FailedPatientCount { get; set; }
    public bool? IsDeleted { get; set; } = false;
    public DateTimeOffset? CompletedDate { get; set; }
    public DateTimeOffset? SoftDeletedDate { get; set; }

    /// <summary>
    /// Where the report stands in data retention. Read from the report; never written back from this model.
    /// </summary>
    public ReportRetentionStatus RetentionStatus { get; set; }

    public List<string> ReportTypes { get; set; } = new();

    internal Guid? GeneratedCreationId { get; private set; }

    internal void EnsureCreationId()
    {
        if (Id == Guid.Empty)
        {
            Id = Guid.NewGuid();
            GeneratedCreationId = Id;
        }
    }

    internal static ReportScheduleModel FromEntity(ReportSchedule reportSchedule)
    {
        return new ReportScheduleModel
        {
            Id = reportSchedule.Id,
            FacilityId = reportSchedule.FacilityId,
            ReportStartDate = reportSchedule.ReportStartDate,
            ReportEndDate = reportSchedule.ReportEndDate,
            Frequency = reportSchedule.Frequency,
            AdHocType = reportSchedule.AdHocType,
            ReportTypes = reportSchedule.ReportTypes.Select(rt => rt.ReportType).ToList(),
            EndOfReportPeriodJobHasRun = reportSchedule.EndOfReportPeriodJobHasRun,
            EnableSubmission = reportSchedule.EnableSubmission,
            IsDeleted = reportSchedule.IsDeleted,
            PayloadRootUri = reportSchedule.PayloadRootUri,
            NhsnOrgId = reportSchedule.NhsnOrgId,
            Status = reportSchedule.Status,
            ReportStatus = reportSchedule.ReportStatus,
            SubmitReportDateTime = reportSchedule.SubmitReportDateTime,
            CreateDate = reportSchedule.CreateDate,
            ModifyDate = reportSchedule.ModifyDate,
            CompletedDate = reportSchedule.CompletedDate,
            SoftDeletedDate = reportSchedule.SoftDeletedDate,
            RetentionStatus = reportSchedule.RetentionStatus,
        };
    }

    public ReportScheduleApiModel ToApiModel()
    {
        return new ReportScheduleApiModel
        {
            Id = Id,
            CreateDate = CreateDate,
            FacilityId = FacilityId,
            Frequency = Frequency,
            ReportStartDate = ReportStartDate.UtcDateTime,
            ReportEndDate = ReportEndDate.UtcDateTime,
            SubmitReportDateTime = SubmitReportDateTime,
            Status = Status,
            // The stored status, for a deleted report too: IsDeleted says it is deleted. A report that was
            // cleaned up keeps the status it had reached, and only an aborted one is Canceled. That decides
            // whether it can be restored (ReportStatusRules.CanRestore).
            ReportStatus = ReportStatus,
            FailedPatientCount = FailedPatientCount,
            AdHocType = AdHocType,
            EndOfReportPeriodJobHasRun = EndOfReportPeriodJobHasRun,
            EnableSubmission = EnableSubmission,
            PayloadRootUri = PayloadRootUri,
            ReportTypes = ReportTypes,
            IsDeleted = IsDeleted,
            CompletedDate = CompletedDate,
            SoftDeletedDate = SoftDeletedDate,
            RetentionStatus = RetentionStatus,
        };
    }
}

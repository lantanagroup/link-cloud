using System.Text.Json.Serialization;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;

namespace LantanaGroup.Link.Shared.Application.Models.Report;

public class ScheduledReportListSummary
{
    public required Guid Id { get; set; }
    public string FacilityId { get; set; } = string.Empty;
    public DateTime ReportStartDate { get; set; }
    public DateTime ReportEndDate { get; set; }
    public bool Submitted => SubmitReportDateTime.HasValue;
    public DateTime? SubmitReportDateTime { get; set; }
    public List<string> ReportTypes { get; set; } = [];
    public Frequency Frequency { get; set; }

    public bool? IsDeleted { get; set; } = false;
    public AdHocType? AdHocType { get; set; }
    public int CensusCount { get; set; }
    public int InitialPopulationCount { get; set; }
    public ScheduledReportMetrics? ReportMetrics { get; set; }
    public string? PayloadRootUri { get; set; }
    public DateTime? CreateDate { get; set; }
    public ScheduleStatus? Status { get; set; }

    /// <summary>
    /// When the report became stuck, in UTC. Null when it is not stuck. Filled by the list, not by the single
    /// summary. See <c>ReportScheduleApiModel.StuckSince</c>.
    /// </summary>
    public DateTimeOffset? StuckSince { get; set; }

    /// <summary>
    /// The report's lifecycle status, as stored: a deleted report keeps the status it had reached, and
    /// <see cref="IsDeleted"/> says it is deleted. Null for a report created before the status existed.
    /// </summary>
    public ReportStatus? ReportStatus { get; set; }

    /// <summary>
    /// Whether the report's end-of-period job has run. It splits a Pending report in two: false is a recurring
    /// report still inside its reporting period, true is a report in progress. See <c>ReportStatusRules</c>.
    /// </summary>
    public bool EndOfReportPeriodJobHasRun { get; set; }

    /// <summary>
    /// When the report's files became whole, or null while they are not. A Completed report can be downloaded
    /// only once this is set. See <c>ReportStatusRules.CanDownload</c>.
    /// </summary>
    public DateTimeOffset? CompletedDate { get; set; }

    /// <summary>
    /// How many of the report's patients are in the Failed reporting status. Filled by the list, not by the
    /// single summary, where it is null. See <c>ReportScheduleApiModel.FailedPatientCount</c>.
    /// </summary>
    public int? FailedPatientCount { get; set; }

    /// <summary>
    /// Where the report stands in data retention. Filled by both the list and the single summary. See
    /// <c>ReportScheduleApiModel.RetentionStatus</c>.
    /// </summary>
    // On the property as well as the enum: see ReportScheduleApiModel.RetentionStatus.
    [JsonConverter(typeof(ReportRetentionStatusJsonConverter))]
    public ReportRetentionStatus RetentionStatus { get; set; }
}

public class ScheduledReportMetrics
{
    public Dictionary<string, int> MeasureIpCounts { get; set; } = new();
    public Dictionary<string, int> ReportStatusCounts { get; set; } = new();
    public Dictionary<string, int> ValidationStatusCounts { get; set; } = new();
}
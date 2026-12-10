namespace LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;

/// <summary>
/// Lightweight summary of data acquisition activity for a report.
/// All fields are computed via DB aggregates — no entity materialisation.
/// Intended for dashboard polling and monitoring.
/// </summary>
public class DataAcquisitionReportSummaryApiModel
{
    public string ReportId { get; set; } = string.Empty;
    public int TotalLogs { get; set; }
    public int TotalPatients { get; set; }
    public int TotalCompletedPatients { get; set; }
    public int TotalResourcesAcquired { get; set; }

    /// <summary>
    /// Earliest <c>ExecutionDate</c> among completed, non-deleted logs for the report.
    /// Null when none of those logs have an execution date.
    /// </summary>
    public DateTime? EarliestExecutionDate { get; set; }

    /// <summary>
    /// Latest <c>ExecutionDate</c> among completed, non-deleted logs for the report.
    /// Null when none of those logs have an execution date.
    /// </summary>
    public DateTime? LatestExecutionDate { get; set; }

    public int TotalRetryAttempts { get; set; }
    public long TotalCompletionTimeMs { get; set; }
    public long AverageCompletionTimeMs => TotalLogs > 0 ? TotalCompletionTimeMs / TotalLogs : 0;
    public List<StatusCountEntry> StatusCounts { get; set; } = [];
    public List<ResourceTypeCountEntry> ResourceTypeCounts { get; set; } = [];

    public class StatusCountEntry
    {
        public string Status { get; set; } = string.Empty;
        public int Count { get; set; }
    }

    public class ResourceTypeCountEntry
    {
        public string ResourceType { get; set; } = string.Empty;
        public int Count { get; set; }
    }
}

/// <summary>
/// Earliest and latest execution dates and the acquired-resource total for one report.
/// Same completed, non-deleted logs as <see cref="DataAcquisitionReportSummaryApiModel.TotalResourcesAcquired"/>.
/// </summary>
public class DataAcquisitionCompletedAcquisitionApiModel
{
    public string ReportId { get; set; } = string.Empty;
    public DateTime? EarliestExecutionDate { get; set; }
    public DateTime? LatestExecutionDate { get; set; }
    public int TotalResourcesAcquired { get; set; }
}

/// <summary>
/// Completed acquisition count for one patient and resource type.
/// Produced by a single group-by on the resource-id table.
/// </summary>
public class AcquiredResourceCountByPatientApiModel
{
    public string PatientId { get; set; } = string.Empty;
    public string ResourceType { get; set; } = string.Empty;
    public int Count { get; set; }
}

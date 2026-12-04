using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using RequestStatus = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.RequestStatus;
using QueryPhase = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.QueryPhase;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;

public class DataAcquisitionLogStatistics
{
    public Dictionary<FhirQueryType, int> QueryTypeCounts { get; set; } = new();
    public Dictionary<QueryPhase, int> QueryPhaseCounts { get; set; } = new();
    public Dictionary<RequestStatus, int> RequestStatusCounts { get; set; } = new();
    public Dictionary<string, int> ResourceTypeCounts { get; set; } = new();
    public Dictionary<string, long> ResourceTypeCompletionTimeMilliseconds { get; set; } = new();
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
    public ResourceCompletionTime FastestCompletionTimeMilliseconds { get; set; } = null!;
    public ResourceCompletionTime SlowestCompletionTimeMilliseconds { get; set; } = null!;
    public long TotalCompletionTimeMilliseconds { get; set; }
    public long AverageCompletionTimeMilliseconds => TotalLogs > 0 ? TotalCompletionTimeMilliseconds / TotalLogs : 0;
}

public record ResourceCompletionTime(string ResourceType, long CompletionTimeMilliseconds);

/// <summary>
/// Earliest and latest execution dates, and the acquired-resource total, for one report.
/// Same logs as <see cref="DataAcquisitionLogStatistics.TotalResourcesAcquired"/>:
/// completed and not deleted. Dates ignore logs whose execution date is null.
/// </summary>
public sealed class CompletedAcquisition
{
    public DateTime? EarliestExecutionDate { get; init; }
    public DateTime? LatestExecutionDate { get; init; }
    public int TotalResourcesAcquired { get; init; }
}

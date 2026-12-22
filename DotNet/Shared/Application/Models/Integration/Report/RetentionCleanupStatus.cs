using System.Text.Json.Serialization;

namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// The overall status of a retention cleanup, a run, or one service's part in a cleanup.
/// </summary>
/// <remarks>
/// A copy of the Report service's own enum, as <see cref="MappingIndicatorStatus"/> is.
/// <c>RetentionApiModelContractTests</c> checks that the two match.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RetentionCleanupStatus
{
    /// <summary>
    /// At least one result is still pending, and none has failed.
    /// </summary>
    InProgress = 0,

    /// <summary>
    /// Every result is completed.
    /// </summary>
    Completed = 1,

    /// <summary>
    /// At least one result has failed, and at least one has completed.
    /// </summary>
    Partial = 2,

    /// <summary>
    /// At least one result has failed, and none has completed.
    /// </summary>
    Failed = 3
}

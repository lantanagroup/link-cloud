using System.Text.Json.Serialization;

namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// What a service's part in a retention cleanup is tied to.
/// </summary>
/// <remarks>
/// A copy of the Report service's own enum, as <see cref="MappingIndicatorStatus"/> is.
/// <c>RetentionApiModelContractTests</c> checks that the two match.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum RetentionParticipantScope
{
    /// <summary>
    /// The service replies with one result per report.
    /// </summary>
    Report = 0,

    /// <summary>
    /// The service replies with one result for the whole cleanup.
    /// </summary>
    Cutoff = 1
}

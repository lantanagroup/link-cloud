using System.Text.Json.Serialization;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.Shared.Application.Enums;

/// <summary>
/// Where a report stands in data retention. Stored on the report by the Report service, returned on
/// its report schedule, and never sent on Kafka.
/// </summary>
/// <remarks>
/// Serialized by name. Services that read the report schedule as JSON compare the name, so a number
/// on the wire would leave every download open. A value this build does not know is read as
/// <see cref="None"/> instead of failing the model it sits on.
/// </remarks>
[JsonConverter(typeof(ReportRetentionStatusJsonConverter))]
public enum ReportRetentionStatus
{
    /// <summary>
    /// The report has never been part of a retention cleanup, so a scheduled run may select it.
    /// </summary>
    None,

    /// <summary>
    /// The report is part of a cleanup that is in progress, partial or failed. Its clinical data can no
    /// longer be downloaded.
    /// </summary>
    PendingDeletion,

    /// <summary>
    /// Every expected report-scoped participant has deleted the report's clinical data.
    /// </summary>
    Scrubbed,
}

using System.Text.Json;
using LantanaGroup.Link.Shared.Application.Enums;

namespace LantanaGroup.Link.Shared.Application.Extensions;

/// <summary>
/// The one place that says what a report's <see cref="ReportRetentionStatus"/> closes off, so every
/// service that refuses a download or a rerun gives the same reason.
/// </summary>
public static class ReportRetentionStatusExtensions
{
    /// <summary>
    /// The name of the retention status on the report schedule JSON that Report returns.
    /// </summary>
    public const string JsonPropertyName = "retentionStatus";

    /// <summary>
    /// Said when a report is part of a cleanup that has not finished, or that partly failed.
    /// </summary>
    public const string PendingDeletionDetail = "The report's clinical data is pending deletion.";

    /// <summary>
    /// Said when a report's clinical data has been removed.
    /// </summary>
    public const string ScrubbedDetail = "The report's clinical data has been removed.";

    /// <summary>
    /// True once the report's clinical data may no longer be downloaded and the report may not be rerun.
    /// </summary>
    public static bool BlocksClinicalData(this ReportRetentionStatus status) =>
        status is ReportRetentionStatus.PendingDeletion or ReportRetentionStatus.Scrubbed;

    /// <summary>
    /// Why the report's clinical data is unavailable, or null when it is available.
    /// </summary>
    public static string? ClinicalDataUnavailableDetail(this ReportRetentionStatus status) => status switch
    {
        ReportRetentionStatus.PendingDeletion => PendingDeletionDetail,
        ReportRetentionStatus.Scrubbed => ScrubbedDetail,
        _ => null,
    };

    /// <summary>
    /// Reads the retention status from a report schedule returned by Report as JSON.
    /// </summary>
    /// <remarks>
    /// A schedule with no status, or with one this build does not know, reads as
    /// <see cref="ReportRetentionStatus.None"/>: a Report that predates the field does not send it, and
    /// such a Report cannot have started a cleanup.
    /// </remarks>
    public static ReportRetentionStatus ReadRetentionStatus(JsonElement reportSchedule)
    {
        if (reportSchedule.ValueKind != JsonValueKind.Object)
        {
            return ReportRetentionStatus.None;
        }

        foreach (var property in reportSchedule.EnumerateObject())
        {
            if (!string.Equals(property.Name, JsonPropertyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return property.Value.ValueKind switch
            {
                JsonValueKind.String when Enum.TryParse<ReportRetentionStatus>(
                        property.Value.GetString(), ignoreCase: true, out var named)
                    && Enum.IsDefined(named) => named,
                JsonValueKind.Number when property.Value.TryGetInt32(out var number)
                    && Enum.IsDefined((ReportRetentionStatus)number) => (ReportRetentionStatus)number,
                _ => ReportRetentionStatus.None,
            };
        }

        return ReportRetentionStatus.None;
    }
}

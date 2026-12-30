using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using System.Text.Json;

namespace LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;

/// <summary>
/// The two fields of a report schedule, as the Report service returns it, that decide what can be done with
/// the report. See <c>ReportStatusRules</c> in Shared for the rules themselves.
/// </summary>
/// <param name="ReportStatus">Null when the schedule has no report status, or one this build does not know.</param>
/// <param name="EndOfReportPeriodJobHasRun">False when the schedule does not carry the flag.</param>
internal readonly record struct ReportScheduleLifecycle(ReportStatus? ReportStatus, bool EndOfReportPeriodJobHasRun)
{
    /// <summary>The status as text for a message, or "not recorded" when there is none.</summary>
    public string StatusText => ReportStatus?.ToString() ?? "not recorded";

    /// <summary>Reads the two fields from a schedule's JSON, whichever casing it was written in.</summary>
    public static ReportScheduleLifecycle Read(JsonElement schedule)
    {
        ReportStatus? status = null;
        if (TryGetProperty(schedule, "reportStatus", out var statusElement)
            && statusElement.ValueKind == JsonValueKind.String
            && Enum.TryParse<ReportStatus>(statusElement.GetString(), ignoreCase: true, out var parsed)
            && Enum.IsDefined(parsed))
        {
            status = parsed;
        }

        var hasRun = TryGetProperty(schedule, "endOfReportPeriodJobHasRun", out var flagElement)
            && flagElement.ValueKind == JsonValueKind.True;

        return new ReportScheduleLifecycle(status, hasRun);
    }

    private static bool TryGetProperty(JsonElement element, string camelCaseName, out JsonElement value)
    {
        value = default;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        return element.TryGetProperty(camelCaseName, out value)
            || element.TryGetProperty(char.ToUpperInvariant(camelCaseName[0]) + camelCaseName[1..], out value);
    }
}

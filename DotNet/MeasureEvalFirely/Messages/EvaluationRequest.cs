using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Models;

namespace LantanaGroup.Link.MeasureEvalFirely.Messages;

/// <summary>
/// A ResourcesNormalized message that has everything an evaluation needs.
/// </summary>
public sealed record EvaluationRequest(
    string FacilityId,
    string PatientId,
    string CorrelationId,
    QueryType Phase,
    string ReportableEvent,
    IReadOnlyList<ScheduledReport> ScheduledReports)
{
    /// <summary>
    /// Checks a message.
    /// </summary>
    /// <exception cref="DeadLetterException">Something is missing. Trying again cannot help.</exception>
    public static EvaluationRequest Create(string? facilityId, ResourcesNormalizedValue? message)
    {
        Require(message is not null, "The message has no value.");

        // Also stops a message in the old schema, whose key held the patient id, from being evaluated under a
        // facility id that is really a JSON key.
        Require(!string.IsNullOrWhiteSpace(message!.PatientId), "Patient ID is null or empty.");
        Require(!string.IsNullOrWhiteSpace(facilityId), "Facility ID is null or empty.");
        Require(!string.IsNullOrWhiteSpace(message.CacheKey), "Cache Key is null or empty.");
        Require(!string.IsNullOrWhiteSpace(message.ReportableEvent), "Reportable Event is null or empty.");
        Require(TryReadPhase(message.QueryType, out var phase), $"Query Type '{message.QueryType}' is not known.");
        Require(message.ScheduledReports is { Count: > 0 }, "Scheduled Reports is null or empty.");
        Require(
            message.ScheduledReports!.All(report => report is { ReportTypes.Count: > 0 }
                                                    && !string.IsNullOrWhiteSpace(report.ReportTrackingId)),
            "A scheduled report has no report types or no tracking ID.");

        return new EvaluationRequest(
            facilityId!, message.PatientId!, message.CacheKey!, phase, message.ReportableEvent!, message.ScheduledReports!);
    }

    public static bool TryReadPhase(string? queryType, out QueryType phase)
    {
        return Enum.TryParse(queryType, ignoreCase: true, out phase) && Enum.IsDefined(phase);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new DeadLetterException(message);
        }
    }
}

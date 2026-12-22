using System.Globalization;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// Builds the audit events of a retention cleanup from Report's cleanup record: one when the cleanup is
/// requested, and one for each report when its outcome is known or changes, and again when a failed report's
/// last participant has answered. See dev-docs/retention-audit.md.
/// </summary>
/// <remarks>
/// Every event carries the cleanup id as its correlation id, so a cleanup's request and its reports' outcomes
/// can be read together. The events hold identifiers, counts and the participants' sanitized error messages,
/// and never clinical data. The service name is filled in when the audit trail writes the event.
/// </remarks>
public static class RetentionAuditEvents
{
    /// <summary>
    /// The audit resource of the event for a whole cleanup.
    /// </summary>
    public const string CleanupResource = "RetentionCleanup";

    /// <summary>
    /// The audit resource of the event for one report in a cleanup.
    /// </summary>
    public const string ReportResource = "Report";

    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    /// <summary>
    /// The event for a cleanup that has just been requested: who asked, the mode, the cutoff, the window when
    /// there is one, and how many reports. It names no facility, because a cleanup can cover several.
    /// </summary>
    public static AuditEventMessage Requested(RetentionCleanup cleanup, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cleanup);

        var reports = cleanup.Reports.Count == 1
            ? $"report {cleanup.Reports.Single().ReportScheduleId}"
            : string.Create(CultureInfo.InvariantCulture, $"{cleanup.Reports.Count} reports");

        return new AuditEventMessage
        {
            FacilityId = null,
            CorrelationId = cleanup.Id.ToString(),
            EventDate = now.UtcDateTime,
            UserId = cleanup.InitiatedByUserId,
            User = cleanup.InitiatedByUserName,
            Action = AuditEventType.Create,
            Resource = CleanupResource,
            ResourceId = cleanup.Id.ToString(),
            Notes = $"Retention cleanup {cleanup.Id} requested: trigger {cleanup.InitiatedBy}; mode " +
                    $"{cleanup.Mode}; cutoff {Timestamp(cleanup.CutoffDateTime)}; " +
                    $"{DescribeWindows(cleanup.Reports)}; {reports}."
        };
    }

    /// <summary>
    /// Where each report stands as the cleanup's results stand: its outcome, and whether every participant
    /// has answered for it. Keyed by the id of its <see cref="RetentionCleanupReport"/> row. Take it before
    /// a change to the results, then pass it to <see cref="ChangedReportOutcomes"/> afterwards.
    /// </summary>
    /// <remarks>
    /// The cleanup must be loaded with its reports and its participants' results. Only report-scoped
    /// participants count, as they do for a report's <c>Scrubbed</c> state.
    /// </remarks>
    public static IReadOnlyDictionary<Guid, RetentionReportStanding> ReportOutcomes(RetentionCleanup cleanup)
    {
        ArgumentNullException.ThrowIfNull(cleanup);

        var statusesByReport = ReportScopedResults(cleanup)
            .ToLookup(entry => entry.Result.RetentionCleanupReportId!.Value, entry => entry.Result.Status);

        return cleanup.Reports.ToDictionary(
            report => report.Id,
            report =>
            {
                var statuses = statusesByReport[report.Id].ToList();

                return new RetentionReportStanding(
                    RetentionCleanupRules.CalculateReportOutcome(statuses),
                    statuses.Count > 0 && !statuses.Contains(RetentionCleanupResultStatus.Pending));
            });
    }

    /// <summary>
    /// The events owed after a change to the cleanup's results: one for every report whose outcome is now
    /// known and differs from what it was in <paramref name="before"/>, and one for every report whose last
    /// participant has now answered. A report still without an outcome gets none, and neither does one that
    /// stands where it stood, so applying the same reply twice yields nothing.
    /// </summary>
    /// <remarks>
    /// The second case is a failed report. Its failure event is written on the first failure, while other
    /// participants are still pending, and what those go on to delete would otherwise never reach the audit
    /// trail. A completed report's last answer is what completes it, so it gets one event either way.
    /// </remarks>
    public static List<AuditEventMessage> ChangedReportOutcomes(
        RetentionCleanup cleanup,
        IReadOnlyDictionary<Guid, RetentionReportStanding> before,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(before);

        var after = ReportOutcomes(cleanup);
        var auditEvents = new List<AuditEventMessage>();

        foreach (var report in cleanup.Reports.OrderBy(r => r.ReportScheduleId))
        {
            var standing = after[report.Id];
            if (standing.Outcome is not { } outcome)
            {
                continue;
            }

            // A report missing from the earlier picture stood nowhere, which is what the default says.
            before.TryGetValue(report.Id, out var previous);
            var outcomeChanged = previous.Outcome != outcome;
            var lastAnswerArrived = standing.AllAnswered && !previous.AllAnswered;

            if (!outcomeChanged && !lastAnswerArrived)
            {
                continue;
            }

            auditEvents.Add(ReportOutcome(cleanup, report, outcome, now));
        }

        return auditEvents;
    }

    /// <summary>
    /// The event for one report whose outcome is known: the report and its facility, what selected it, when
    /// the cleanup started and the outcome was reached, and every report-scoped participant's result, count
    /// and error. A failure is recorded as well as a success, under the same action.
    /// </summary>
    /// <remarks>
    /// While a participant is still pending the results read as "Results so far", so a reader knows another
    /// event follows once the last one has answered. A report completes with its last completion and fails
    /// with its first failure, and the time given is that one.
    /// </remarks>
    public static AuditEventMessage ReportOutcome(RetentionCleanup cleanup,
                                                  RetentionCleanupReport report,
                                                  RetentionReportOutcome outcome,
                                                  DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(cleanup);
        ArgumentNullException.ThrowIfNull(report);

        var results = ReportScopedResults(cleanup)
            .Where(entry => entry.Result.RetentionCleanupReportId == report.Id)
            .OrderBy(entry => entry.ServiceName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var answeredAt = results
            .Where(entry => entry.Result.Status == ResultStatusFor(outcome))
            .Select(entry => entry.Result.CompletedDateTime)
            .ToList();
        var reached = (outcome == RetentionReportOutcome.Completed ? answeredAt.Max() : answeredAt.Min()) ?? now;
        var resultsLabel = results.Any(entry => entry.Result.Status == RetentionCleanupResultStatus.Pending)
            ? "Results so far"
            : "Results";

        return new AuditEventMessage
        {
            FacilityId = report.FacilityId,
            CorrelationId = cleanup.Id.ToString(),
            EventDate = now.UtcDateTime,
            UserId = cleanup.InitiatedByUserId,
            User = cleanup.InitiatedByUserName,
            Action = AuditEventType.Delete,
            Resource = ReportResource,
            ResourceId = report.ReportScheduleId.ToString(),
            Notes = $"Report {report.ReportScheduleId} {DescribeOutcome(outcome, cleanup.Mode)} by retention " +
                    $"cleanup {cleanup.Id}: trigger {cleanup.InitiatedBy}; mode {cleanup.Mode}; cutoff " +
                    $"{Timestamp(report.CutoffDateTime)}; {DescribeWindows([report])}; started " +
                    $"{Timestamp(cleanup.InitiatedDateTime)}; {outcome.ToString().ToLowerInvariant()} " +
                    $"{Timestamp(reached)}. {resultsLabel}: " +
                    $"{string.Join("; ", results.Select(entry => DescribeResult(entry.ServiceName, entry.Result)))}."
        };
    }

    private static IEnumerable<(string ServiceName, RetentionCleanupResult Result)> ReportScopedResults(
        RetentionCleanup cleanup)
    {
        return cleanup.Participants
            .Where(participant => participant.Scope == RetentionParticipantScope.Report)
            .SelectMany(participant => participant.Results
                .Where(result => result.RetentionCleanupReportId.HasValue)
                .Select(result => (participant.ServiceName, result)));
    }

    private static RetentionCleanupResultStatus ResultStatusFor(RetentionReportOutcome outcome)
    {
        return outcome == RetentionReportOutcome.Completed
            ? RetentionCleanupResultStatus.Completed
            : RetentionCleanupResultStatus.Failed;
    }

    private static string DescribeOutcome(RetentionReportOutcome outcome, RetentionMode mode)
    {
        var action = mode == RetentionMode.Purge ? "permanently deleted" : "scrubbed";

        return outcome == RetentionReportOutcome.Completed ? $"was {action}" : $"could not be {action}";
    }

    // The window is per report, so a cleanup whose facilities have different windows lists each once.
    private static string DescribeWindows(IEnumerable<RetentionCleanupReport> reports)
    {
        var windows = reports
            .Where(report => report.RetentionWindowUnit.HasValue && report.RetentionWindowCount.HasValue)
            .Select(report => string.Create(CultureInfo.InvariantCulture,
                                            $"{report.RetentionWindowCount} {report.RetentionWindowUnit}"))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        return windows.Count switch
        {
            0 => "no window",
            1 => $"window {windows[0]}",
            _ => $"windows {string.Join(", ", windows)}"
        };
    }

    private static string DescribeResult(string serviceName, RetentionCleanupResult result)
    {
        if (result.Status == RetentionCleanupResultStatus.Pending)
        {
            return $"{serviceName}: Pending";
        }

        var described = string.Create(CultureInfo.InvariantCulture,
                                      $"{serviceName}: {result.Status}, {result.RecordsAffected ?? 0} records");

        // The participant's own description, which the contract keeps free of stack traces and PHI.
        return result.Status == RetentionCleanupResultStatus.Failed && !string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? $"{described}, {result.ErrorMessage.Trim().TrimEnd('.')}"
            : described;
    }

    private static string Timestamp(DateTimeOffset value)
    {
        return value.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
    }
}

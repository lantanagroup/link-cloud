using LantanaGroup.Link.Report.Domain.Enums;

namespace LantanaGroup.Link.Report.Domain.Models;

/// <summary>
/// Where one report stands in a retention cleanup, as far as its audit trail is concerned. See
/// dev-docs/retention-audit.md.
/// </summary>
/// <param name="Outcome">The report's outcome, or null while it is not known.</param>
/// <param name="AllAnswered">
/// Whether every report-scoped participant has answered for the report, so no result is still pending. A
/// completed report always has; a failed one has only once the participants that had not failed it have
/// answered too.
/// </param>
public readonly record struct RetentionReportStanding(RetentionReportOutcome? Outcome, bool AllAnswered);

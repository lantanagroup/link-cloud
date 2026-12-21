namespace LantanaGroup.Link.Report.Domain.Models;

/// <summary>
/// What a retention run requested.
/// </summary>
/// <param name="CleanupCount">
/// The cleanups recorded and sent to the participants.
/// </param>
/// <param name="ReportCount">
/// The reports those cleanups cover.
/// </param>
/// <param name="SkippedReportCount">
/// The eligible reports another cleanup took first.
/// </param>
/// <param name="StoppedReason">
/// Why the run stopped before it had handled every eligible report. Null when it handled them all.
/// </param>
public sealed record RetentionRunOutcome(int CleanupCount,
                                         int ReportCount,
                                         int SkippedReportCount,
                                         string? StoppedReason = null);

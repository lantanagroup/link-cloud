namespace LantanaGroup.Link.Report.Domain.Models;

/// <summary>
/// A retention run that at least one service has not finished answering.
/// </summary>
/// <param name="RunId">
/// The run's id.
/// </param>
/// <param name="StartedDateTime">
/// When the run recorded its first cleanup, in UTC.
/// </param>
public sealed record ActiveRetentionRun(Guid RunId, DateTimeOffset StartedDateTime);

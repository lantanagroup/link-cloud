using LantanaGroup.Link.Shared.Application.Models.Kafka;

namespace LantanaGroup.Link.Report.Application.Interfaces;

/// <summary>
/// Writes the audit events of a retention cleanup. See dev-docs/retention-audit.md.
/// </summary>
public interface IRetentionAuditTrail
{
    /// <summary>
    /// Publishes the events, in order, through the shared audit publisher. Call it after the change the
    /// events describe is committed. It never throws: an event that cannot be published is counted and
    /// logged, because the change has already happened.
    /// </summary>
    Task WriteAsync(IReadOnlyCollection<AuditEventMessage> auditEvents, CancellationToken cancellationToken);
}

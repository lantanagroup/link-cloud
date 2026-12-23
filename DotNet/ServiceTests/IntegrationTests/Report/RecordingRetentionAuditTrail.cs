using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report;

/// <summary>
/// Keeps the audit events a retention cleanup wrote, in order, instead of publishing them.
/// </summary>
internal sealed class RecordingRetentionAuditTrail : IRetentionAuditTrail
{
    private readonly List<AuditEventMessage> _written = [];

    /// <summary>
    /// A copy of every event written so far.
    /// </summary>
    public IReadOnlyList<AuditEventMessage> Written
    {
        get
        {
            lock (_written)
            {
                return [.. _written];
            }
        }
    }

    public Task WriteAsync(IReadOnlyCollection<AuditEventMessage> auditEvents, CancellationToken cancellationToken)
    {
        // Replies are applied concurrently in some tests.
        lock (_written)
        {
            _written.AddRange(auditEvents);
        }

        return Task.CompletedTask;
    }
}

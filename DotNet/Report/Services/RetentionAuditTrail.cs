using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// Writes a retention cleanup's audit events through the shared <see cref="IAuditPublisher"/>, the same way
/// every audited REST endpoint's event leaves a service. See dev-docs/retention-audit.md.
/// </summary>
/// <remarks>
/// <para>
/// The events are published after the cleanup's change is committed, so a failure cannot undo it. The shared
/// publisher retries, then counts and logs an event it could not deliver; this class does the same for a
/// publisher that fails outright, and never throws. Until the transactional outbox replaces the publisher, an
/// event can therefore be lost, as it can for any other audited change. Report's cleanup record still holds
/// each participant's latest result, but it is not a history: a result that a later reply replaced is gone
/// with the lost event.
/// </para>
/// <para>
/// The events go out one at a time. The publisher is scoped to the unit of work, and its outbox replacement
/// will write through the unit of work's database context, which cannot take concurrent calls.
/// </para>
/// </remarks>
public class RetentionAuditTrail : IRetentionAuditTrail
{
    private readonly IAuditPublisher _publisher;
    private readonly IAuditMetrics _metrics;
    private readonly ServiceInformation _serviceInformation;
    private readonly ILogger<RetentionAuditTrail> _logger;

    /// <summary>
    /// Creates the audit trail.
    /// </summary>
    public RetentionAuditTrail(IAuditPublisher publisher,
                               IAuditMetrics metrics,
                               ServiceInformation serviceInformation,
                               ILogger<RetentionAuditTrail> logger)
    {
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _serviceInformation = serviceInformation ?? throw new ArgumentNullException(nameof(serviceInformation));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task WriteAsync(IReadOnlyCollection<AuditEventMessage> auditEvents,
                                 CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(auditEvents);

        // The short name the service is configured under, which the Audit UI filters on.
        var serviceName = string.IsNullOrWhiteSpace(_serviceInformation.ServiceConfigName)
            ? _serviceInformation.ServiceName
            : _serviceInformation.ServiceConfigName;

        foreach (var auditEvent in auditEvents)
        {
            auditEvent.ServiceName = serviceName;

            try
            {
                await _publisher.PublishAsync(auditEvent, cancellationToken);
            }
            catch (Exception ex)
            {
                // The shared publisher accounts for its own failures and returns, so this is a publisher
                // that broke that contract. The change is committed either way, so the event is written off.
                _metrics.PublishFailed(auditEvent.Resource);
                _logger.LogError(ex,
                    "Audit event for {Action} {Resource} {ResourceId} of retention cleanup {RetentionCleanupId} " +
                    "was not published and the publisher failed outright; the change it describes is already " +
                    "committed.",
                    auditEvent.Action.SanitizeForLog(),
                    auditEvent.Resource.SanitizeForLog(),
                    auditEvent.ResourceId.SanitizeForLog(),
                    auditEvent.CorrelationId.SanitizeForLog());
            }
        }
    }
}

using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Shared.Application.Health;

/// <summary>
/// Reports Unhealthy when one of the service's Kafka listeners has failed, or has been busy on one message for
/// longer than <see cref="KafkaListenerHealthSettings.MaxBusyTime"/>. See dev-docs/kafka-listener-loops.md.
/// </summary>
public sealed class KafkaListenersHealthCheck : IHealthCheck
{
    private readonly IEnumerable<IHostedService> _hostedServices;
    private readonly IOptions<KafkaListenerHealthSettings> _settings;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Creates the check over the service's hosted services, of which the Kafka listeners are a part.
    /// </summary>
    public KafkaListenersHealthCheck(IEnumerable<IHostedService> hostedServices,
                                     IOptions<KafkaListenerHealthSettings> settings,
                                     TimeProvider timeProvider)
    {
        _hostedServices = hostedServices ?? throw new ArgumentNullException(nameof(hostedServices));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    /// <summary>
    /// Checks every listener and names each one that is unhealthy.
    /// </summary>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context,
                                                    CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var maxBusyTime = _settings.Value.GetMaxBusyTime();
        var data = new Dictionary<string, object>();
        var problems = new List<string>();

        var statuses = _hostedServices
            .OfType<IKafkaListenerStatusSource>()
            .Select(source => source.Status);

        foreach (var status in statuses)
        {
            var current = status.Current;
            var elapsed = now - current.Since;
            data[status.ListenerName] = $"{current.State} since {current.Since:O}";

            var problem = Describe(status, current.State, elapsed, maxBusyTime);
            if (problem is not null)
            {
                problems.Add(problem);
            }
        }

        if (problems.Count == 0)
        {
            return Task.FromResult(HealthCheckResult.Healthy(data: data));
        }

        return Task.FromResult(HealthCheckResult.Unhealthy(string.Join(" ", problems), data: data));
    }

    private static string? Describe(KafkaListenerStatus status,
                                    KafkaListenerState state,
                                    TimeSpan elapsed,
                                    TimeSpan maxBusyTime)
    {
        if (state == KafkaListenerState.Failed)
        {
            return $"Kafka listener {status.ListenerName} on topic {status.TopicName} has stopped consuming.";
        }

        if (state == KafkaListenerState.Busy && elapsed > maxBusyTime)
        {
            return $"Kafka listener {status.ListenerName} on topic {status.TopicName} has been busy on one " +
                   $"message for {ToWholeSeconds(elapsed)}, longer than the {ToWholeSeconds(maxBusyTime)} allowed.";
        }

        return null;
    }

    private static string ToWholeSeconds(TimeSpan time)
    {
        return TimeSpan.FromSeconds(Math.Floor(time.TotalSeconds)).ToString("c");
    }
}

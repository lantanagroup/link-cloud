namespace LantanaGroup.Link.Shared.Application.Models.Configs;

/// <summary>
/// Settings for the Kafka listener health check, bound from the <c>KafkaListenerHealth</c> section.
/// See dev-docs/kafka-listener-loops.md.
/// </summary>
public class KafkaListenerHealthSettings
{
    /// <summary>
    /// The default for <see cref="MaxBusyTime"/>: twice Kafka's default <c>max.poll.interval.ms</c>, past which
    /// the consumer has already been dropped from its group.
    /// </summary>
    public static readonly TimeSpan DefaultMaxBusyTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a listener may spend on one message, or one error, before the check reports it Unhealthy.
    /// A listener waiting for messages is healthy however long it waits.
    /// </summary>
    public TimeSpan MaxBusyTime { get; set; } = DefaultMaxBusyTime;
}

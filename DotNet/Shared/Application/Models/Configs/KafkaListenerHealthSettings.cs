using System.Xml;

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
    public const string DefaultMaxBusyTime = "PT10M";

    /// <summary>
    /// How long a listener may spend on one message, or one error, before the check reports it Unhealthy, as an
    /// ISO 8601 duration such as <c>PT10M</c>. A listener waiting for messages is healthy however long it waits.
    /// </summary>
    public string MaxBusyTime { get; set; } = DefaultMaxBusyTime;

    /// <summary>
    /// Reads <see cref="MaxBusyTime"/>. Returns false unless it is an ISO 8601 duration greater than zero.
    /// </summary>
    public bool TryGetMaxBusyTime(out TimeSpan maxBusyTime)
    {
        maxBusyTime = TimeSpan.Zero;

        if (string.IsNullOrWhiteSpace(MaxBusyTime))
        {
            return false;
        }

        try
        {
            maxBusyTime = XmlConvert.ToTimeSpan(MaxBusyTime);
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            return false;
        }

        return maxBusyTime > TimeSpan.Zero;
    }

    /// <summary>
    /// Reads <see cref="MaxBusyTime"/>, which startup validation has already checked.
    /// </summary>
    public TimeSpan GetMaxBusyTime()
    {
        if (TryGetMaxBusyTime(out var maxBusyTime))
        {
            return maxBusyTime;
        }

        throw new InvalidOperationException(
            $"KafkaListenerHealth:MaxBusyTime '{MaxBusyTime}' is not an ISO 8601 duration greater than zero.");
    }
}

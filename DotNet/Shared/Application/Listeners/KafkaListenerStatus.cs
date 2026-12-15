namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// The live state of one Kafka listener's consume loop. The loop writes it; the listener health check reads it
/// from another thread.
/// </summary>
public sealed class KafkaListenerStatus
{
    private KafkaListenerStatusSnapshot _current;

    /// <summary>
    /// Creates the status of a listener whose loop has not started yet.
    /// </summary>
    public KafkaListenerStatus(string listenerName, string topicName, DateTimeOffset createdAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listenerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(topicName);

        ListenerName = listenerName;
        TopicName = topicName;
        _current = new KafkaListenerStatusSnapshot(KafkaListenerState.Starting, createdAt);
    }

    /// <summary>
    /// The listener's name, as it appears in its log messages.
    /// </summary>
    public string ListenerName { get; }

    /// <summary>
    /// The topic the listener consumes.
    /// </summary>
    public string TopicName { get; }

    /// <summary>
    /// The listener's current state and when it entered it.
    /// </summary>
    public KafkaListenerStatusSnapshot Current => Volatile.Read(ref _current);

    /// <summary>
    /// Records a new state. Only the listener's own loop calls this, outside tests.
    /// </summary>
    public void Set(KafkaListenerState state, DateTimeOffset since)
    {
        Volatile.Write(ref _current, new KafkaListenerStatusSnapshot(state, since));
    }
}

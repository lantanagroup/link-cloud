namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// What a Kafka listener's consume loop is doing. See dev-docs/kafka-listener-loops.md.
/// </summary>
public enum KafkaListenerState
{
    /// <summary>
    /// The loop has not yet asked for its first message.
    /// </summary>
    Starting,

    /// <summary>
    /// The loop is inside <c>Consume</c>, waiting for a message. Healthy however long it lasts.
    /// </summary>
    Waiting,

    /// <summary>
    /// The topic does not exist, and the loop is waiting before it consumes again.
    /// </summary>
    WaitingForTopic,

    /// <summary>
    /// The loop has received a message, or hit an error, and has not yet asked for the next message.
    /// </summary>
    Busy,

    /// <summary>
    /// The loop ended because the service is stopping.
    /// </summary>
    Stopped,

    /// <summary>
    /// The loop ended on a failure it could not recover from.
    /// </summary>
    Failed
}

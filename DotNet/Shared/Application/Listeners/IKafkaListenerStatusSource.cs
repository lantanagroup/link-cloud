namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// A hosted service that reports the state of its Kafka consume loop. The listener health check finds the running
/// listeners through this interface.
/// </summary>
public interface IKafkaListenerStatusSource
{
    /// <summary>
    /// The live state of the listener's consume loop.
    /// </summary>
    KafkaListenerStatus Status { get; }
}

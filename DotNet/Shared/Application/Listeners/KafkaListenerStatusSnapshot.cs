namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// A Kafka listener's state, and when it entered that state.
/// </summary>
/// <param name="State">
/// What the listener's consume loop is doing.
/// </param>
/// <param name="Since">
/// When the loop entered <paramref name="State"/>.
/// </param>
public sealed record KafkaListenerStatusSnapshot(KafkaListenerState State, DateTimeOffset Since);

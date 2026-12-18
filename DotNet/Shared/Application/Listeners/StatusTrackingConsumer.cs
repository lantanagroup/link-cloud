using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Kafka;

namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// Wraps a listener's consumer so the loop's status follows each <c>Consume</c>: waiting while it blocks, busy
/// from the moment it returns a message. Every other member passes straight through.
/// </summary>
internal sealed class StatusTrackingConsumer<TKey, TValue> : IConsumer<TKey, TValue>
{
    private readonly IConsumer<TKey, TValue> _inner;
    private readonly KafkaListenerStatus _status;
    private readonly TimeProvider _timeProvider;

    public StatusTrackingConsumer(IConsumer<TKey, TValue> inner, KafkaListenerStatus status, TimeProvider timeProvider)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        KafkaAssignmentRegistry.RegisterWrapper(this, _inner);
    }

    public Handle Handle => _inner.Handle;

    public string Name => _inner.Name;

    public string MemberId => _inner.MemberId;

    public List<TopicPartition> Assignment => _inner.Assignment;

    public List<string> Subscription => _inner.Subscription;

    public IConsumerGroupMetadata ConsumerGroupMetadata => _inner.ConsumerGroupMetadata;

    public ConsumeResult<TKey, TValue> Consume(int millisecondsTimeout)
    {
        return Track(() => _inner.Consume(millisecondsTimeout));
    }

    public ConsumeResult<TKey, TValue> Consume(CancellationToken cancellationToken = default)
    {
        return Track(() => _inner.Consume(cancellationToken));
    }

    public ConsumeResult<TKey, TValue> Consume(TimeSpan timeout)
    {
        return Track(() => _inner.Consume(timeout));
    }

    public int AddBrokers(string brokers)
    {
        return _inner.AddBrokers(brokers);
    }

    public void SetSaslCredentials(string username, string password)
    {
        _inner.SetSaslCredentials(username, password);
    }

    public void Subscribe(IEnumerable<string> topics)
    {
        _inner.Subscribe(topics);
    }

    public void Subscribe(string topic)
    {
        _inner.Subscribe(topic);
    }

    public void Unsubscribe()
    {
        _inner.Unsubscribe();
    }

    public void Assign(TopicPartition partition)
    {
        _inner.Assign(partition);
    }

    public void Assign(TopicPartitionOffset partition)
    {
        _inner.Assign(partition);
    }

    public void Assign(IEnumerable<TopicPartitionOffset> partitions)
    {
        _inner.Assign(partitions);
    }

    public void Assign(IEnumerable<TopicPartition> partitions)
    {
        _inner.Assign(partitions);
    }

    public void IncrementalAssign(IEnumerable<TopicPartitionOffset> partitions)
    {
        _inner.IncrementalAssign(partitions);
    }

    public void IncrementalAssign(IEnumerable<TopicPartition> partitions)
    {
        _inner.IncrementalAssign(partitions);
    }

    public void IncrementalUnassign(IEnumerable<TopicPartition> partitions)
    {
        _inner.IncrementalUnassign(partitions);
    }

    public void Unassign()
    {
        _inner.Unassign();
    }

    public void StoreOffset(ConsumeResult<TKey, TValue> result)
    {
        _inner.StoreOffset(result);
    }

    public void StoreOffset(TopicPartitionOffset offset)
    {
        _inner.StoreOffset(offset);
    }

    public List<TopicPartitionOffset> Commit()
    {
        var committed = _inner.Commit();
        if (committed is not null)
        {
            KafkaAssignmentRegistry.Remember(this, committed.Where(item => !item.Offset.IsSpecial));
        }
        return committed;
    }

    public void Commit(IEnumerable<TopicPartitionOffset> offsets)
    {
        KafkaAssignmentRegistry.Remember(this, offsets);
        _inner.Commit(offsets);
    }

    public void Commit(ConsumeResult<TKey, TValue> result)
    {
        KafkaAssignmentRegistry.RememberResult(this, result);
        _inner.Commit(result);
    }

    public void Seek(TopicPartitionOffset tpo)
    {
        _inner.Seek(tpo);
    }

    public void Pause(IEnumerable<TopicPartition> partitions)
    {
        _inner.Pause(partitions);
    }

    public void Resume(IEnumerable<TopicPartition> partitions)
    {
        _inner.Resume(partitions);
    }

    public List<TopicPartitionOffset> Committed(TimeSpan timeout)
    {
        return _inner.Committed(timeout);
    }

    public List<TopicPartitionOffset> Committed(IEnumerable<TopicPartition> partitions, TimeSpan timeout)
    {
        return _inner.Committed(partitions, timeout);
    }

    public Offset Position(TopicPartition partition)
    {
        return _inner.Position(partition);
    }

    public List<TopicPartitionOffset> OffsetsForTimes(IEnumerable<TopicPartitionTimestamp> timestampsToSearch,
                                                      TimeSpan timeout)
    {
        return _inner.OffsetsForTimes(timestampsToSearch, timeout);
    }

    public WatermarkOffsets GetWatermarkOffsets(TopicPartition topicPartition)
    {
        return _inner.GetWatermarkOffsets(topicPartition);
    }

    public WatermarkOffsets QueryWatermarkOffsets(TopicPartition topicPartition, TimeSpan timeout)
    {
        return _inner.QueryWatermarkOffsets(topicPartition, timeout);
    }

    public void Close()
    {
        _inner.Close();
    }

    public void Dispose()
    {
        _inner.Dispose();
    }

    private ConsumeResult<TKey, TValue> Track(Func<ConsumeResult<TKey, TValue>> consume)
    {
        _status.Set(KafkaListenerState.Waiting, _timeProvider.GetUtcNow());

        // A throw leaves the state to the loop, which knows whether it is a missing topic, an error or a stop.
        var result = consume();

        // A timed-out Consume returns null: the loop is still waiting, not handling anything.
        if (result is not null)
        {
            _status.Set(KafkaListenerState.Busy, _timeProvider.GetUtcNow());
        }

        return result!;
    }
}

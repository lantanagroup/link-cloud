using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// A mocked Kafka consumer that plays its script from Consume, one step per call (throw an exception or return a
/// record), then stops the host the way a shutdown during Consume would. Runs a listener until that stop.
/// </summary>
internal sealed class ScriptedConsumer<TKey, TValue> : IDisposable
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly Queue<Func<ConsumeResult<TKey, TValue>>> _script = new();

    /// <summary>
    /// Creates the mock and scripts its Consume.
    /// </summary>
    public ScriptedConsumer()
    {
        Mock
            .Setup(consumer => consumer.Subscription)
            .Returns(new List<string>());

        Mock
            .Setup(consumer => consumer.Consume(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(token =>
            {
                if (_script.TryDequeue(out var step))
                {
                    return step();
                }

                _stop.Cancel();
                token.ThrowIfCancellationRequested();
                return null!;
            });
    }

    /// <summary>
    /// The consumer mock, for verifying commits and other calls.
    /// </summary>
    public Mock<IConsumer<TKey, TValue>> Mock { get; } = new();

    /// <summary>
    /// Queues an exception for the next Consume call.
    /// </summary>
    public ScriptedConsumer<TKey, TValue> ThenThrow(Exception exception)
    {
        _script.Enqueue(() => throw exception);
        return this;
    }

    /// <summary>
    /// Queues a record for the next Consume call to return.
    /// </summary>
    public ScriptedConsumer<TKey, TValue> ThenReturn(ConsumeResult<TKey, TValue> result)
    {
        _script.Enqueue(() => result);
        return this;
    }

    /// <summary>
    /// Starts the listener and waits for it to stop once the script runs out.
    /// </summary>
    public async Task RunAsync(BackgroundService listener)
    {
        await listener.StartAsync(_stop.Token);
        await listener.ExecuteTask!.WaitAsync(RunTimeout);
    }

    /// <summary>
    /// Builds a consume error for a record at the given offset, with the given key and headers, as the client raises
    /// it when the record can't be deserialized.
    /// </summary>
    public static ConsumeException UndeserializableRecord(string topic,
                                                          long offset,
                                                          byte[]? key = null,
                                                          Headers? headers = null)
    {
        var record = new ConsumeResult<byte[], byte[]>
        {
            TopicPartitionOffset = new TopicPartitionOffset(topic, 0, offset),
            Message = new Message<byte[], byte[]> { Key = key!, Headers = headers ?? new Headers() }
        };

        return new ConsumeException(record, new Error(ErrorCode.Local_ValueDeserialization));
    }

    /// <summary>
    /// Releases the stop token source.
    /// </summary>
    public void Dispose()
    {
        _stop.Dispose();
    }
}

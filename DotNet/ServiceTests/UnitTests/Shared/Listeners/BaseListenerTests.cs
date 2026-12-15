using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers what BaseListener adds to the shared consume loop: how it handles a record that can't be consumed,
/// including the first one since startup, and other client errors.
/// </summary>
[Trait("Category", "UnitTests")]
public class BaseListenerTests
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly Mock<IConsumer<string, string>> _consumer = new();
    private readonly Mock<IKafkaConsumerFactory<string, string>> _consumerFactory = new();
    private readonly Mock<IDeadLetterExceptionHandler<string, string, string>> _deadLetter = new();
    private readonly Mock<ITransientExceptionHandler<string, string, string>> _transient = new();
    private readonly CapturingLogger<BaseListener<string, string, string, string, string>> _logger = new();
    private readonly Queue<Func<ConsumeResult<string, string>>> _script = new();

    public BaseListenerTests()
    {
        _consumerFactory
            .Setup(factory => factory.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                                     It.IsAny<IDeserializer<string>>(),
                                                     It.IsAny<IDeserializer<string>>()))
            .Returns(_consumer.Object);

        _consumer
            .Setup(consumer => consumer.Consume(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(token =>
            {
                if (_script.TryDequeue(out var step))
                {
                    return step();
                }

                // Script exhausted: stop the host, as a shutdown during Consume would.
                _stop.Cancel();
                token.ThrowIfCancellationRequested();
                return null!;
            });
    }

    [Fact]
    public async Task ExecuteAsync_FirstRecordCannotBeConsumed_DeadLettersItAndConsumesNext()
    {
        var undeserializable = new ConsumeException(
            new ConsumeResult<byte[], byte[]> { TopicPartitionOffset = new TopicPartitionOffset("String", 0, 5) },
            new Error(ErrorCode.Local_ValueDeserialization));
        _script.Enqueue(() => throw undeserializable);
        _script.Enqueue(() => Message("facility-a", "next message", 6));
        var listener = CreateListener();

        await RunAsync(listener);

        _deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, string.Empty), Times.Once);
        // The record's own offset, as the listeners commit today; what this test checks is that the loop carries on.
        _consumer.Verify(consumer => consumer.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                         offsets => offsets.Single().Offset.Value == 5)),
                         Times.Once);
        Assert.Equal(["next message"], listener.HandledValues);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ExecuteAsync_ClientError_LogsErrorAndConsumesAgain()
    {
        _script.Enqueue(() => throw new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));
        _script.Enqueue(() => Message("facility-a", "after the error", 1));
        var listener = CreateListener();

        await RunAsync(listener);

        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("Kafka client error", error.Message);
        Assert.Equal(["after the error"], listener.HandledValues);
        _deadLetter.Verify(handler => handler.HandleConsumeException(It.IsAny<ConsumeException>(),
                                                                     It.IsAny<string>()),
                           Times.Never);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private static ConsumeResult<string, string> Message(string facilityId, string value, long offset)
    {
        return new ConsumeResult<string, string>
        {
            TopicPartitionOffset = new TopicPartitionOffset("String", 0, offset),
            Message = new Message<string, string> { Key = facilityId, Value = value, Headers = new Headers() }
        };
    }

    private TestBaseListener CreateListener()
    {
        return new TestBaseListener(_logger, _consumerFactory.Object, _deadLetter.Object, _transient.Object)
        {
            MissingTopicRetryDelay = TimeSpan.Zero
        };
    }

    private async Task RunAsync(TestBaseListener listener)
    {
        await listener.StartAsync(_stop.Token);
        await listener.ExecuteTask!.WaitAsync(RunTimeout);
    }
}

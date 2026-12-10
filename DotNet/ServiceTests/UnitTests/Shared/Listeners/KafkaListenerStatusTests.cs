using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.Extensions.Time.Testing;
using Moq;
using UnitTests.Shared.Auditing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers the status the consume loop reports for the listener health check: waiting while it blocks in Consume,
/// busy while it handles a message or an error, and how it ended.
/// </summary>
[Trait("Category", "UnitTests")]
public class KafkaListenerStatusTests : IDisposable
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly Mock<IConsumer<string, string>> _consumer = new();
    private readonly CapturingLogger<TestKafkaListener> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
    private readonly Queue<Func<ConsumeResult<string, string>>> _script = new();

    public KafkaListenerStatusTests()
    {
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
    public void Status_BeforeTheLoopStarts_IsStartingAndNamesTheListener()
    {
        var listener = CreateListener();

        Assert.Equal(KafkaListenerState.Starting, listener.Status.Current.State);
        Assert.Equal(nameof(TestKafkaListener), listener.Status.ListenerName);
        Assert.Equal(TestKafkaListener.Topic, listener.Status.TopicName);
    }

    [Fact]
    public async Task ExecuteAsync_InsideConsume_StatusIsWaitingSinceTheCall()
    {
        var listener = CreateListener();
        KafkaListenerStatusSnapshot? duringConsume = null;
        _script.Enqueue(() =>
        {
            duringConsume = listener.Status.Current;
            return null!;
        });

        await RunAsync(listener);

        Assert.Equal(new KafkaListenerStatusSnapshot(KafkaListenerState.Waiting, _time.GetUtcNow()), duringConsume);
    }

    [Fact]
    public async Task ExecuteAsync_MessageReturned_StatusIsBusySinceItArrived()
    {
        var listener = CreateListener();
        var arrivedAt = _time.GetUtcNow().AddMinutes(5);
        _script.Enqueue(() =>
        {
            // The loop waited five minutes for this message.
            _time.SetUtcNow(arrivedAt);
            return Record();
        });

        await RunAsync(listener);

        Assert.Equal([KafkaListenerState.Busy], listener.StatesAfterConsume);
        Assert.Equal(arrivedAt, listener.Status.Current.Since);
    }

    [Fact]
    public async Task ExecuteAsync_ConsumeTimesOutWithoutAMessage_StatusStaysWaiting()
    {
        var listener = CreateListener();
        _script.Enqueue(() => null!);

        await RunAsync(listener);

        Assert.Equal([KafkaListenerState.Waiting], listener.StatesAfterConsume);
    }

    [Fact]
    public async Task ExecuteAsync_LoopError_StatusIsBusyWhileItIsHandled()
    {
        var listener = CreateListener();
        _script.Enqueue(() => throw new ConsumeException(new ConsumeResult<byte[], byte[]>(),
                                                         new Error(ErrorCode.Local_ValueDeserialization)));

        await RunAsync(listener);

        Assert.Equal([KafkaListenerState.Busy], listener.StatesInHandleLoopError);
    }

    [Fact]
    public async Task ExecuteAsync_TopicMissing_StatusIsWaitingForTopicUntilTheStop()
    {
        var listener = CreateListener(missingTopicRetryDelay: TimeSpan.FromMinutes(1));
        _script.Enqueue(() => throw new ConsumeException(new ConsumeResult<byte[], byte[]>(),
                                                         new Error(ErrorCode.UnknownTopicOrPart)));

        await listener.StartAsync(_stop.Token);
        await WaitForStateAsync(listener, KafkaListenerState.WaitingForTopic);
        _stop.Cancel();
        await listener.ExecuteTask!.WaitAsync(RunTimeout);

        Assert.Equal(KafkaListenerState.Stopped, listener.Status.Current.State);
    }

    [Fact]
    public async Task ExecuteAsync_ShutdownRequested_StatusIsStopped()
    {
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Equal(KafkaListenerState.Stopped, listener.Status.Current.State);
    }

    [Fact]
    public async Task ExecuteAsync_FatalKafkaError_StatusIsFailed()
    {
        var listener = CreateListener();
        _script.Enqueue(() => throw new KafkaException(new Error(ErrorCode.Local_Fatal, "fatal", true)));

        await Assert.ThrowsAsync<KafkaException>(() => RunAsync(listener));

        Assert.Equal(KafkaListenerState.Failed, listener.Status.Current.State);
    }

    [Fact]
    public async Task ExecuteAsync_LoopEnds_DisposesTheListenersOwnConsumer()
    {
        var listener = CreateListener();

        await RunAsync(listener);

        _consumer.Verify(consumer => consumer.Close(), Times.Once);
        _consumer.Verify(consumer => consumer.Dispose(), Times.Once);
    }

    public void Dispose()
    {
        _stop.Dispose();
    }

    private static ConsumeResult<string, string> Record()
    {
        return new ConsumeResult<string, string>
        {
            TopicPartitionOffset = new TopicPartitionOffset(TestKafkaListener.Topic, 0, 1),
            Message = new Message<string, string> { Key = "key", Value = "value" }
        };
    }

    private static async Task WaitForStateAsync(TestKafkaListener listener, KafkaListenerState expected)
    {
        using var timeout = new CancellationTokenSource(RunTimeout);

        while (listener.Status.Current.State != expected)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), timeout.Token);
        }
    }

    private TestKafkaListener CreateListener(TimeSpan? missingTopicRetryDelay = null)
    {
        return new TestKafkaListener(_logger, _consumer.Object)
        {
            MissingTopicRetryDelay = missingTopicRetryDelay ?? TimeSpan.Zero,
            TimeProvider = _time
        };
    }

    private async Task RunAsync(TestKafkaListener listener)
    {
        await listener.StartAsync(_stop.Token);
        await listener.ExecuteTask!.WaitAsync(RunTimeout);
    }
}

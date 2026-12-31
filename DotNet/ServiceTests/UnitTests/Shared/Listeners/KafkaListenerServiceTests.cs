using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// Covers the consume loop every listener inherits: it waits on a missing topic, stops the service on anything
/// it can't recover from, and ends quietly only when the host stops.
/// </summary>
[Trait("Category", "UnitTests")]
public class KafkaListenerServiceTests
{
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(10);

    private readonly CancellationTokenSource _stop = new();
    private readonly Mock<IConsumer<string, string>> _consumer = new();
    private readonly CapturingLogger<TestKafkaListener> _logger = new();
    private readonly Queue<Action> _script = new();
    private int _consumeCalls;

    public KafkaListenerServiceTests()
    {
        _consumer
            .Setup(consumer => consumer.Consume(It.IsAny<CancellationToken>()))
            .Returns<CancellationToken>(token =>
            {
                _consumeCalls++;

                if (_script.TryDequeue(out var step))
                {
                    step();
                    return null!;
                }

                // Script exhausted: stop the host, as a shutdown during Consume would.
                _stop.Cancel();
                token.ThrowIfCancellationRequested();
                return null!;
            });
    }

    [Fact]
    public async Task ExecuteAsync_TopicMissing_LogsErrorOnceAndConsumesAgain()
    {
        _script.Enqueue(() => throw MissingTopic());
        _script.Enqueue(() => throw MissingTopic());
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Equal(3, _consumeCalls);
        Assert.Equal(1, listener.ConsumersCreated);
        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains(TestKafkaListener.Topic, error.Message);
        Assert.Contains("does not exist", error.Message);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Debug);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
        Assert.Empty(listener.HandledErrors);
        _consumer.Verify(consumer => consumer.Subscribe(TestKafkaListener.Topic), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_FixedPartition_AssignsItAndDoesNotSubscribe()
    {
        var listener = new TestKafkaListener(_logger, _consumer.Object) { FixedPartition = 1 };

        await RunAsync(listener);

        _consumer.Verify(consumer => consumer.Assign(new TopicPartition(TestKafkaListener.Topic, 1)), Times.Once);
        _consumer.Verify(consumer => consumer.Subscribe(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_FatalKafkaError_LogsCriticalAndFaults()
    {
        var fatal = new KafkaException(new Error(ErrorCode.Local_Fatal, "fatal", true));
        _script.Enqueue(() => throw fatal);
        var listener = CreateListener();

        var thrown = await Assert.ThrowsAsync<KafkaException>(() => RunAsync(listener));

        Assert.Same(fatal, thrown);
        AssertSingleCritical();
        Assert.Empty(listener.HandledErrors);
        _consumer.Verify(consumer => consumer.Close(), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_ConsumerDisposed_LogsCriticalAndFaults()
    {
        _script.Enqueue(() => throw new ObjectDisposedException("consumer"));
        var listener = CreateListener();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => RunAsync(listener));

        AssertSingleCritical();
        Assert.Empty(listener.HandledErrors);
    }

    [Fact]
    public async Task ExecuteAsync_HandleLoopErrorThrows_LogsCriticalAndFaults()
    {
        var handlerFailure = new InvalidOperationException("handler failed");
        _script.Enqueue(() => throw new InvalidOperationException("consume failed"));
        var listener = CreateListener(handlerFailure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(listener));

        Assert.Same(handlerFailure, thrown);
        AssertSingleCritical();
        _consumer.Verify(consumer => consumer.Close(), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_ConsumerDisposedWhileStopping_LogsWarningAndStopsWithoutCritical()
    {
        _script.Enqueue(() =>
        {
            _stop.Cancel();
            throw new ObjectDisposedException("scope");
        });
        var listener = CreateListener();

        await RunAsync(listener);

        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("while the service was stopping", warning.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
        _consumer.Verify(consumer => consumer.Close(), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_KafkaClientErrorWhileStopping_LogsWarningWithoutHandlingIt()
    {
        _script.Enqueue(() =>
        {
            _stop.Cancel();
            throw new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone"));
        });
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Empty(listener.HandledErrors);
        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("while the service was stopping", warning.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task ExecuteAsync_TopicMissingWhileStopping_LogsWarningWithoutReportingTheTopic()
    {
        _script.Enqueue(() =>
        {
            _stop.Cancel();
            throw MissingTopic();
        });
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Equal(1, _consumeCalls);
        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("while the service was stopping", warning.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task ExecuteAsync_ShutdownRequested_StopsWithoutCriticalAndClosesConsumer()
    {
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Equal(1, _consumeCalls);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
        Assert.Collection(_logger.Entries,
                          started => Assert.Contains("started consuming topic", started.Message),
                          stopped => Assert.Contains("service is stopping", stopped.Message));
        Assert.All(_logger.Entries, entry => Assert.Equal(LogLevel.Information, entry.Level));
        _consumer.Verify(consumer => consumer.Close(), Times.Once);
        _consumer.Verify(consumer => consumer.Dispose(), Times.Once);
    }

    [Fact]
    public async Task ExecuteAsync_KafkaClientError_CallsHandleLoopErrorAndConsumesAgain()
    {
        var failure = new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone"));
        _script.Enqueue(() => throw failure);
        var listener = CreateListener();

        await RunAsync(listener);

        Assert.Equal(2, _consumeCalls);
        Assert.Same(failure, Assert.Single(listener.HandledErrors));
        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("Kafka client error", error.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ExecuteAsync_ErrorNotFromKafka_LogsCriticalAndFaults()
    {
        var failure = new InvalidOperationException("record handling failed");
        _script.Enqueue(() => throw failure);
        var listener = CreateListener();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(listener));

        Assert.Same(failure, thrown);
        Assert.Equal(1, _consumeCalls);
        Assert.Same(failure, Assert.Single(listener.HandledErrors));
        AssertSingleCritical();
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ExecuteAsync_ProduceFailed_LogsCriticalAndFaults()
    {
        var failure = new ProduceException<string, string>(new Error(ErrorCode.Local_QueueFull, "queue full"),
                                                           new DeliveryResult<string, string>());
        _script.Enqueue(() => throw failure);
        var listener = CreateListener();

        var thrown = await Assert.ThrowsAsync<ProduceException<string, string>>(() => RunAsync(listener));

        Assert.Same(failure, thrown);
        Assert.Equal(1, _consumeCalls);
        AssertSingleCritical();
    }

    [Fact]
    public async Task ExecuteAsync_CancellationNotFromShutdown_LogsCriticalAndFaults()
    {
        _script.Enqueue(() => throw new OperationCanceledException());
        var listener = CreateListener();

        await Assert.ThrowsAsync<OperationCanceledException>(() => RunAsync(listener));

        Assert.Equal(1, _consumeCalls);
        Assert.IsType<OperationCanceledException>(Assert.Single(listener.HandledErrors));
        AssertSingleCritical();
    }

    [Fact]
    public async Task ExecuteAsync_CloseThrows_LogsWarningAndStopsNormally()
    {
        _consumer
            .Setup(consumer => consumer.Close())
            .Throws(new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));
        var listener = CreateListener();

        await RunAsync(listener);

        var warning = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("could not close", warning.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
    }

    private static ConsumeException MissingTopic()
    {
        return new ConsumeException(new ConsumeResult<byte[], byte[]>(), new Error(ErrorCode.UnknownTopicOrPart));
    }

    private TestKafkaListener CreateListener(Exception? handleLoopErrorThrows = null)
    {
        return new TestKafkaListener(_logger, _consumer.Object)
        {
            MissingTopicRetryDelay = TimeSpan.Zero,
            HandleLoopErrorThrows = handleLoopErrorThrows
        };
    }

    private async Task RunAsync(TestKafkaListener listener)
    {
        await listener.StartAsync(_stop.Token);
        await listener.ExecuteTask!.WaitAsync(RunTimeout);
    }

    private void AssertSingleCritical()
    {
        var critical = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Critical);
        Assert.Contains(nameof(TestKafkaListener), critical.Message);
        Assert.Contains(TestKafkaListener.Topic, critical.Message);
    }
}

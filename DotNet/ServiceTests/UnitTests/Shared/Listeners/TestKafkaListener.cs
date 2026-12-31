using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Listeners;
using Microsoft.Extensions.Logging;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// The smallest listener on <see cref="KafkaListenerService{TKey, TValue}"/>: each iteration is one
/// <c>Consume</c> call, so a test scripts the loop through the mocked consumer.
/// </summary>
internal sealed class TestKafkaListener : KafkaListenerService<string, string>
{
    /// <summary>
    /// The topic the listener consumes.
    /// </summary>
    public const string Topic = "TestTopic";

    private readonly IConsumer<string, string> _consumer;

    /// <summary>
    /// Creates a listener that hands the loop <paramref name="consumer"/>.
    /// </summary>
    public TestKafkaListener(ILogger logger, IConsumer<string, string> consumer)
        : base(logger, Topic)
    {
        _consumer = consumer;
    }

    /// <summary>
    /// How many times the loop asked for a consumer.
    /// </summary>
    public int ConsumersCreated { get; private set; }

    /// <summary>
    /// Every exception the loop passed to <see cref="HandleLoopErrorAsync"/>.
    /// </summary>
    public List<Exception> HandledErrors { get; } = [];

    /// <summary>
    /// When set, <see cref="HandleLoopErrorAsync"/> throws it instead of logging.
    /// </summary>
    public Exception? HandleLoopErrorThrows { get; init; }

    /// <summary>
    /// The loop's state each time <c>Consume</c> returned a message to the listener.
    /// </summary>
    public List<KafkaListenerState> StatesAfterConsume { get; } = [];

    /// <summary>
    /// The loop's state each time it passed an exception to <see cref="HandleLoopErrorAsync"/>.
    /// </summary>
    public List<KafkaListenerState> StatesInHandleLoopError { get; } = [];

    /// <summary>
    /// When set, the listener assigns this partition instead of subscribing.
    /// </summary>
    public int? FixedPartition { get; init; }

    protected override void StartConsuming(IConsumer<string, string> consumer)
    {
        if (FixedPartition is { } partition)
        {
            consumer.Assign(new TopicPartition(Topic, partition));
            return;
        }

        base.StartConsuming(consumer);
    }

    protected override IConsumer<string, string> CreateConsumer()
    {
        ConsumersCreated++;
        return _consumer;
    }

    protected override Task ConsumeOnceAsync(IConsumer<string, string> consumer, CancellationToken cancellationToken)
    {
        consumer.Consume(cancellationToken);
        StatesAfterConsume.Add(Status.Current.State);
        return Task.CompletedTask;
    }

    protected override async Task HandleLoopErrorAsync(IConsumer<string, string> consumer,
                                                       Exception exception,
                                                       CancellationToken cancellationToken)
    {
        HandledErrors.Add(exception);
        StatesInHandleLoopError.Add(Status.Current.State);

        if (HandleLoopErrorThrows is not null)
        {
            throw HandleLoopErrorThrows;
        }

        await base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
    }
}

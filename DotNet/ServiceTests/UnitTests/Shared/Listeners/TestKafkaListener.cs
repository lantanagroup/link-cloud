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

    protected override IConsumer<string, string> CreateConsumer()
    {
        ConsumersCreated++;
        return _consumer;
    }

    protected override Task ConsumeOnceAsync(IConsumer<string, string> consumer, CancellationToken cancellationToken)
    {
        consumer.Consume(cancellationToken);
        return Task.CompletedTask;
    }

    protected override async Task HandleLoopErrorAsync(IConsumer<string, string> consumer,
                                                       Exception exception,
                                                       CancellationToken cancellationToken)
    {
        HandledErrors.Add(exception);

        if (HandleLoopErrorThrows is not null)
        {
            throw HandleLoopErrorThrows;
        }

        await base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
    }
}

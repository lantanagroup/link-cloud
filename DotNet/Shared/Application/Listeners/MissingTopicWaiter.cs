using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// Handles a listener's topic not existing: reports it once at Error, then waits so the loop can go back to
/// consuming on the same consumer. See dev-docs/kafka-listener-loops.md.
/// </summary>
public class MissingTopicWaiter
{
    /// <summary>
    /// How long a listener waits before consuming again when its topic does not exist.
    /// </summary>
    public static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(30);

    private readonly ILogger _logger;
    private readonly string _listenerName;
    private readonly string _topic;
    private readonly TimeSpan _retryDelay;
    private bool _reported;

    /// <summary>
    /// Creates a waiter for one listener's topic. Keep <paramref name="retryDelay"/> well under the consumer's
    /// <c>max.poll.interval.ms</c>, because the consumer does not take part in its group while it waits.
    /// </summary>
    public MissingTopicWaiter(ILogger logger, string listenerName, string topic, TimeSpan retryDelay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(retryDelay, TimeSpan.Zero);

        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _listenerName = listenerName;
        _topic = topic;
        _retryDelay = retryDelay;
    }

    /// <summary>
    /// Whether a consume error means the subscribed topic does not exist.
    /// </summary>
    public static bool IsMissingTopic(ConsumeException exception)
    {
        return exception.Error.Code == ErrorCode.UnknownTopicOrPart;
    }

    /// <summary>
    /// Logs the missing topic (Error the first time, Debug after that) and waits the retry delay. Throws
    /// <see cref="OperationCanceledException"/> if the host stops while it waits.
    /// </summary>
    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        if (_reported)
        {
            _logger.LogDebug("Topic {Topic} for Kafka listener {Listener} still does not exist.",
                             _topic,
                             _listenerName);
        }
        else
        {
            _logger.LogError("Topic {Topic} does not exist, so Kafka listener {Listener} cannot consume from it; " +
                             "checking again every {RetryDelay}. Creating the topic is enough: the listener " +
                             "picks it up without a restart.",
                             _topic,
                             _listenerName,
                             _retryDelay);
            _reported = true;
        }

        await Task.Delay(_retryDelay, cancellationToken);
    }
}

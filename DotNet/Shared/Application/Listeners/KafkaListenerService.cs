using Confluent.Kafka;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LantanaGroup.Link.Shared.Application.Listeners;

/// <summary>
/// Base for a Kafka listener. Owns the consume loop, so the loop waits on a missing topic, stops the service on
/// anything it can't recover from, and never ends quietly while the service keeps running. It also reports what
/// the loop is doing, for the listener health check. See dev-docs/kafka-listener-loops.md.
/// </summary>
public abstract class KafkaListenerService<TKey, TValue> : BackgroundService, IKafkaListenerStatusSource
{
    private readonly ILogger _logger;

    /// <summary>
    /// Sets the logger the loop reports to, and the one topic the listener consumes.
    /// </summary>
    protected KafkaListenerService(ILogger logger, string topicName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topicName);

        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        TopicName = topicName;
        Status = new KafkaListenerStatus(GetType().Name, topicName, TimeProvider.System.GetUtcNow());
    }

    /// <summary>
    /// How long the loop waits before consuming again while its topic does not exist. Tests set it to zero.
    /// </summary>
    public TimeSpan MissingTopicRetryDelay { get; init; } = MissingTopicWaiter.DefaultRetryDelay;

    /// <summary>
    /// The clock the loop stamps its status with. Tests set a fake one.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// What the loop is doing, and since when.
    /// </summary>
    public KafkaListenerStatus Status { get; }

    /// <summary>
    /// The topic this listener consumes.
    /// </summary>
    protected string TopicName { get; }

    /// <summary>
    /// The topics this listener subscribes to. Defaults to <see cref="TopicName"/> alone;
    /// listeners that also consume a per-service redrive topic override this.
    /// </summary>
    protected virtual IReadOnlyList<string> SubscriptionTopics => [TopicName];

    private string ListenerName => GetType().Name;

    /// <summary>
    /// Creates a new consumer for the loop. The base class subscribes it to <see cref="TopicName"/>, and closes
    /// and disposes it when the loop ends.
    /// </summary>
    protected abstract IConsumer<TKey, TValue> CreateConsumer();

    /// <summary>
    /// Consumes and handles one message, including its commit and its routing to the retry or error topic.
    /// Called repeatedly until the service stops.
    /// </summary>
    protected abstract Task ConsumeOnceAsync(IConsumer<TKey, TValue> consumer, CancellationToken cancellationToken);

    /// <summary>
    /// Handles an exception that escaped <see cref="ConsumeOnceAsync"/>, other than a missing topic, a shutdown or
    /// an unrecoverable failure. The default logs a Kafka client error at Error and the loop consumes again; it
    /// throws anything else, which ends the loop and stops the service. An exception thrown from an override does
    /// the same.
    /// </summary>
    protected virtual Task HandleLoopErrorAsync(IConsumer<TKey, TValue> consumer,
                                                Exception exception,
                                                CancellationToken cancellationToken)
    {
        // Anything else may have cut short a record that was received but not committed. Consuming on would let
        // the next commit pass it, so stop instead: after the restart the record is read again.
        if (!IsClientError(exception))
        {
            return Task.FromException(exception);
        }

        _logger.LogError(exception,
                         "Kafka listener {Listener} on topic {Topic} hit a Kafka client error; consuming again.",
                         ListenerName,
                         TopicName);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Runs the loop on a thread-pool thread. A cancellation is a normal stop only when the host is stopping;
    /// anything else is logged at Critical and thrown, so .NET's default <c>StopHost</c> behavior stops the
    /// service and it is restarted.
    /// </summary>
    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Run(() => RunConsumerLoopAsync(stoppingToken), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            MarkStopped();
            return;
        }
        catch (Exception ex) when (stoppingToken.IsCancellationRequested)
        {
            // Once the host is stopping, a failure is most likely work cut off by shutdown (a disposed scope or
            // provider), not a reason to restart a service that is already stopping.
            _logger.LogWarning(ex,
                               "Kafka listener {Listener} on topic {Topic} failed while the service was stopping.",
                               ListenerName,
                               TopicName);
            MarkStopped();
            return;
        }
        catch (Exception ex)
        {
            SetStatus(KafkaListenerState.Failed);
            _logger.LogCritical(ex,
                                "Kafka listener {Listener} on topic {Topic} failed and stopped consuming; " +
                                "stopping the service so that it is restarted.",
                                ListenerName,
                                TopicName);
            throw;
        }

        // The loop only returns once the host is stopping; every other exit throws.
        MarkStopped();
    }

    private static bool IsUnrecoverable(Exception exception)
    {
        return exception is KafkaException { Error.IsFatal: true } or ObjectDisposedException;
    }

    private static bool IsClientError(Exception exception)
    {
        // A failed produce (a retry, dead-letter or audit message) is a Kafka exception too, but it means the
        // record's own handling failed.
        return exception is KafkaException && !IsProduceException(exception);
    }

    private static bool IsProduceException(Exception exception)
    {
        for (var type = exception.GetType(); type is not null; type = type.BaseType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ProduceException<,>))
            {
                return true;
            }
        }

        return false;
    }

    private async Task RunConsumerLoopAsync(CancellationToken stoppingToken)
    {
        SetStatus(KafkaListenerState.Starting);
        using var consumer = new StatusTrackingConsumer<TKey, TValue>(CreateConsumer(), Status, TimeProvider);
        var missingTopic = new MissingTopicWaiter(_logger, ListenerName, TopicName, MissingTopicRetryDelay);

        try
        {
            var subscriptionTopics = SubscriptionTopics;             if (subscriptionTopics.Count == 1)             {                 consumer.Subscribe(subscriptionTopics[0]);             }             else             {                 consumer.Subscribe(subscriptionTopics);             }
            _logger.LogInformation("Kafka listener {Listener} started consuming topic {Topic}.",
                                   ListenerName,
                                   TopicName);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await ConsumeOnceAsync(consumer, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception) when (stoppingToken.IsCancellationRequested)
                {
                    // Not a failure to recover from, a missing topic included: ExecuteAsync reports it as part of
                    // the stop.
                    throw;
                }
                catch (ConsumeException ex) when (MissingTopicWaiter.IsMissingTopic(ex))
                {
                    SetStatus(KafkaListenerState.WaitingForTopic);
                    await missingTopic.WaitAsync(stoppingToken);
                }
                catch (Exception ex) when (IsUnrecoverable(ex))
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // Handling an error can block too (a dead-letter produce, a commit), so it counts as busy.
                    SetStatus(KafkaListenerState.Busy);
                    await HandleLoopErrorAsync(consumer, ex, stoppingToken);
                }
            }
        }
        finally
        {
            CloseConsumer(consumer);
        }
    }

    private void CloseConsumer(IConsumer<TKey, TValue> consumer)
    {
        try
        {
            consumer.Close();
        }
        catch (Exception ex)
        {
            // A failure here must not hide why the loop ended.
            _logger.LogWarning(ex,
                               "Kafka listener {Listener} could not close its consumer on topic {Topic} cleanly.",
                               ListenerName,
                               TopicName);
        }
    }

    private void SetStatus(KafkaListenerState state)
    {
        Status.Set(state, TimeProvider.GetUtcNow());
    }

    private void MarkStopped()
    {
        SetStatus(KafkaListenerState.Stopped);
        LogStopped();
    }

    private void LogStopped()
    {
        _logger.LogInformation("Kafka listener {Listener} on topic {Topic} stopped because the service is stopping.",
                               ListenerName,
                               TopicName);
    }
}

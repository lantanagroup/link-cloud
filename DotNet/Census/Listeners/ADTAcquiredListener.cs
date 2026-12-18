using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Census.Application.Models.Messages;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Census.Application.Settings;
using LantanaGroup.Link.Shared.Application.Error;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Census.Listeners;

/// <summary>
/// Consumes ADTAcquired events, keyed by facility so that a facility's events are applied in the order they were read.
/// </summary>
public class ADTAcquiredListener : KafkaListenerService<string, ADTAcquired>
{
    private readonly IKafkaConsumerFactory<string, ADTAcquired> _kafkaConsumerFactory;
    private readonly ILogger<ADTAcquiredListener> _logger;
    private readonly IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired> _deadLetterExceptionHandler;
    private readonly ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired> _transientExceptionHandler;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEventProducerService<PatientEvent> _eventProducerService;

    private string ClassName => GetType().Name;

    public ADTAcquiredListener(
        IKafkaConsumerFactory<string, ADTAcquired> kafkaConsumerFactory,
        ILogger<ADTAcquiredListener> logger,
        IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired> deadLetterExceptionHandler,
        ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired> transientExceptionHandler,
        IServiceScopeFactory scopeFactory,
        IEventProducerService<PatientEvent> eventProducerService)
        : base(logger, nameof(KafkaTopic.ADTAcquired))
    {
        _kafkaConsumerFactory = kafkaConsumerFactory;
        _logger = logger;
        _deadLetterExceptionHandler = deadLetterExceptionHandler;
        _transientExceptionHandler = transientExceptionHandler;
        _scopeFactory = scopeFactory;
        _eventProducerService = eventProducerService;

        _transientExceptionHandler.Topic = nameof(KafkaTopic.ADTAcquired) + "-Retry";
        _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.ADTAcquired) + "-Error";
    }

    /// <summary>
    /// Creates the Census consumer for the ADTAcquired topic.
    /// </summary>
    protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, CensusConstants.ServiceName);

    protected override IConsumer<string, ADTAcquired> CreateConsumer()
    {
        var consumerConfig = new ConsumerConfig
        {
            GroupId = CensusConstants.ServiceName,
            EnableAutoCommit = false
        };

        return _kafkaConsumerFactory.CreateConsumer(consumerConfig);
    }

    /// <summary>
    /// Consumes one event, routes a failure to the retry or error topic, and commits it.
    /// </summary>
    protected override async Task ConsumeOnceAsync(IConsumer<string, ADTAcquired> consumer,
                                                   CancellationToken cancellationToken)
    {
        await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            var facilityId = result.Message.Key;
            var accounted = false;

            try
            {
                await ProcessMessageAsync(result, consumeCancellationToken);
                accounted = true;
            }
            catch (DeadLetterException ex)
            {
                accounted = await DeadLetterCommit.AccountAsync(
                    _deadLetterExceptionHandler.HandleException(result, ex, facilityId),
                    consumer, result, _logger, consumeCancellationToken);
            }
            catch (TransientException ex)
            {
                _transientExceptionHandler.HandleException(result, ex, facilityId);
                accounted = true;
            }
            catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                _transientExceptionHandler.HandleException(result, new TransientException("Operation canceled (non-shutdown): " + ex.Message, ex), facilityId);
                accounted = true;
            }
            catch (Exception ex)
            {
                accounted = await DeadLetterCommit.AccountAsync(
                    _deadLetterExceptionHandler.HandleException(result, new DeadLetterException(ClassName + " Exception thrown: " + ex.Message), facilityId),
                    consumer, result, _logger, consumeCancellationToken);
            }
            finally
            {
                if (accounted && !consumeCancellationToken.IsCancellationRequested)
                {
                    consumer.SafeCommit(result, _logger);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
    /// </summary>
    protected override Task HandleLoopErrorAsync(IConsumer<string, ADTAcquired> consumer,
                                                 Exception exception,
                                                 CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException consumeException)
        {
            _logger.LogError(exception, "Error encountered in {Name}", ClassName);
            consumer.SafeCommit(_logger);
            return Task.CompletedTask;
        }

        _logger.LogError(consumeException,
                         "Error consuming message for topics: [{Topics}] at {Timestamp}",
                         string.Join(", ", consumer.Subscription),
                         DateTime.UtcNow);

        _deadLetterExceptionHandler.HandleConsumeException(consumeException, string.Empty);

        var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
        var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
        consumer.SafeCommit(offsets, _logger);
        return Task.CompletedTask;
    }

    public async Task ProcessMessageAsync(ConsumeResult<string, ADTAcquired> result, CancellationToken cancellationToken)
    {
        if (result.Message.Value == null)
        {
            throw new DeadLetterException($"{ClassName}: ADTAcquired event value segment missing");
        }

        if (string.IsNullOrWhiteSpace(result.Message.Key))
        {
            throw new DeadLetterException($"{ClassName}: ADTAcquired event key (facility id) missing");
        }

        _logger.LogDebug("Consuming ADTAcquired event (Facility = {FacilityId})", result.Message.Key.SanitizeForLog());

        using var scope = _scopeFactory.CreateScope();
        var adtEventService = scope.ServiceProvider.GetRequiredService<IAdtEventService>();

        // The changes are rolled back on failure, and repeated messages are recognized if they were not
        try
        {
            var messages = await adtEventService.ProcessEvents(result.Message.Key, result.Message.Value, cancellationToken);
            await _eventProducerService.ProduceEventsAsync(result.Message.Key, messages, cancellationToken);
        }
        catch (Exception ex) when (DatabaseTransientFailure.IsTransient(ex) || ex is KafkaException)
        {
            throw new TransientException("Error processing ADTAcquired event: " + ex.Message, ex);
        }
    }
}

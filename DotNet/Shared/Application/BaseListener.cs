using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.Extensions.Logging;

namespace LantanaGroup.Link.Shared.Application;
public abstract class BaseListener<MessageType, ConsumeKeyType, ConsumeValueType, ProduceKeyType, ProduceValueType>
    : KafkaListenerService<ConsumeKeyType, ConsumeValueType>
{
    protected readonly ILogger<BaseListener<MessageType, ConsumeKeyType, ConsumeValueType, ProduceKeyType, ProduceValueType>> Logger;
    protected readonly IKafkaConsumerFactory<ConsumeKeyType, ConsumeValueType> KafkaConsumerFactory;
    protected readonly IDeadLetterExceptionHandler<MessageType, ConsumeKeyType, ConsumeValueType> DeadLetterConsumerHandler;
    protected readonly ITransientExceptionHandler<MessageType, ConsumeKeyType, ConsumeValueType> TransientExceptionHandler;
    protected readonly ServiceInformation ServiceInformation;

    private ConsumeResult<ConsumeKeyType, ConsumeValueType>? _lastConsumeResult;

    protected BaseListener(
        ILogger<BaseListener<MessageType, ConsumeKeyType, ConsumeValueType, ProduceKeyType, ProduceValueType>> logger,
        IKafkaConsumerFactory<ConsumeKeyType, ConsumeValueType> kafkaConsumerFactory,
        IDeadLetterExceptionHandler<MessageType, ConsumeKeyType, ConsumeValueType> deadLetterConsumerHandler,
        IDeadLetterExceptionHandler<MessageType, string, string> deadLetterConsumerErrorHandler,
        ITransientExceptionHandler<MessageType, ConsumeKeyType, ConsumeValueType> transientExceptionHandler,
        ServiceInformation serviceInformation)
        : base(logger, typeof(MessageType).Name)
    {
        Logger = logger ?? throw new ArgumentNullException(nameof(logger));
        KafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentNullException(nameof(kafkaConsumerFactory));
        DeadLetterConsumerHandler = deadLetterConsumerHandler ?? throw new ArgumentNullException(nameof(deadLetterConsumerHandler));
        TransientExceptionHandler = transientExceptionHandler ?? throw new ArgumentNullException(nameof(transientExceptionHandler));
        ServiceInformation = serviceInformation ?? throw new ArgumentNullException(nameof(serviceInformation));

        //configure error handlers topic names
        DeadLetterConsumerHandler.Topic = $"{this.TopicName}-Error";
        TransientExceptionHandler.Topic = $"{this.TopicName}-Retry";

    }

    /// <summary>
    /// Creates the consumer from the subclass's <see cref="CreateConsumerConfig"/>.
    /// </summary>
    /// <summary>
    /// False when this service does not host a consumer for its retry topic.
    /// Failures then go to the error topic instead of a topic nobody reads.
    /// </summary>
    protected virtual bool RetryFailures => true;

    protected override IReadOnlyList<string> SubscriptionTopics
    {
        get
        {
            var serviceName = string.IsNullOrWhiteSpace(ServiceInformation.ServiceConfigName)
                ? ServiceInformation.ServiceName
                : ServiceInformation.ServiceConfigName;
            return KafkaTopicNames.Subscription(TopicName, serviceName);
        }
    }

    protected override IConsumer<ConsumeKeyType, ConsumeValueType> CreateConsumer()
    {
        return KafkaConsumerFactory.CreateConsumer(CreateConsumerConfig());
    }

    /// <summary>
    /// Consumes one message, hands it to <see cref="ExecuteListenerAsync"/>, routes a failure to the retry or
    /// error topic, and commits it.
    /// </summary>
    protected override Task ConsumeOnceAsync(IConsumer<ConsumeKeyType, ConsumeValueType> consumer,
                                             CancellationToken cancellationToken)
    {
        return consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            ConsumeResult<ConsumeKeyType, ConsumeValueType>? consumeResult = result;
            _lastConsumeResult = consumeResult;
            var accounted = false;

            async Task<bool> AccountDeadLetterAsync(Exception ex)
            {
                if (consumeResult == null)
                {
                    return false;
                }

                return await DeadLetterCommit.AccountAsync(
                    DeadLetterConsumerHandler.HandleException(consumeResult, ex, ExtractFacilityId(consumeResult)),
                    consumer,
                    consumeResult,
                    Logger,
                    consumeCancellationToken);
            }

            try
            {
                if (consumeResult != null)
                {
                    await ExecuteListenerAsync(consumeResult, consumeCancellationToken);
                    accounted = true;
                }
            }
            catch (DeadLetterException ex)
            {
                accounted = await AccountDeadLetterAsync(ex);
            }
            catch (TransientException ex)
            {
                if (RetryFailures)
                {
                    TransientExceptionHandler.HandleException(consumeResult, ex, ExtractFacilityId(consumeResult));
                    accounted = true;
                }
                else
                {
                    accounted = await AccountDeadLetterAsync(ex);
                }
            }
            catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Logger.LogError(ex,
                    "Unhandled exception in listener for {ServiceName} on topic {Topic}",
                    ServiceInformation.ServiceConfigName, this.TopicName);

                if (RetryFailures)
                {
                    TransientExceptionHandler.HandleException(consumeResult, new TransientException($"{ServiceInformation.ServiceConfigName} Exception thrown: " + ex.Message, ex), ExtractFacilityId(consumeResult));
                    accounted = true;
                }
                else
                {
                    accounted = await AccountDeadLetterAsync(new DeadLetterException($"{ServiceInformation.ServiceConfigName} Exception thrown: " + ex.Message, ex));
                }
            }
            finally
            {
                if (accounted && consumeResult != null && !consumeCancellationToken.IsCancellationRequested)
                    consumer.SafeCommit(consumeResult, Logger);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be consumed (for example, one that can't be deserialized) to the error
    /// topic and commits its offset, including when it is the first record since startup. Logs anything else.
    /// </summary>
    protected override Task HandleLoopErrorAsync(IConsumer<ConsumeKeyType, ConsumeValueType> consumer,
                                                 Exception exception,
                                                 CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException consumeException)
        {
            Logger.LogError(exception, "Kafka client error in {ServiceName} on topic {Topic}",
                ServiceInformation.ServiceConfigName, this.TopicName);
            return Task.CompletedTask;
        }

        var facilityId = _lastConsumeResult is null ? string.Empty : ExtractFacilityId(_lastConsumeResult);

        DeadLetterConsumerHandler.HandleConsumeException(consumeException, facilityId);

        var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
        var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
        consumer.SafeCommit(offsets, Logger);

        return Task.CompletedTask;
    }

    protected abstract ConsumerConfig CreateConsumerConfig();
    protected abstract string ExtractFacilityId(ConsumeResult<ConsumeKeyType, ConsumeValueType> consumeResult);
    protected abstract string ExtractCorrelationId(ConsumeResult<ConsumeKeyType, ConsumeValueType> consumeResult);
    protected abstract Task ExecuteListenerAsync(ConsumeResult<ConsumeKeyType, ConsumeValueType> consumeResult, CancellationToken cancellationToken = default);
}

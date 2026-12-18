
using Confluent.Kafka;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Settings;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models;
using System.Threading;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Shared.Application.Error;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Census.Application.Models.Messages;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using Microsoft.Extensions.DependencyInjection;

namespace LantanaGroup.Link.Census.Listeners
{
    public class CernerPatientsAcquiredListener : KafkaListenerService<string, CernerPatientsAcquired>
    {
        private readonly IKafkaConsumerFactory<string, CernerPatientsAcquired> _kafkaConsumerFactory;
        private readonly ILogger<PatientListsAcquiredListener> _logger;
        private readonly IDeadLetterExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired> _deadLetterExceptionHandler;
        private readonly ITransientExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired> _transientExceptionHandler;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IEventProducerService<PatientEvent> _eventProducerService;

        private string ClassName => this.GetType().Name;

        public CernerPatientsAcquiredListener(IKafkaConsumerFactory<string, CernerPatientsAcquired> kafkaConsumerFactory, ILogger<PatientListsAcquiredListener> logger, IDeadLetterExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired> deadLetterExceptionHandler, ITransientExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired> transientExceptionHandler, IServiceScopeFactory scopeFactory, IEventProducerService<PatientEvent> eventProducerService)
            : base(logger, nameof(KafkaTopic.CernerPatientsAcquired))
        {
            _kafkaConsumerFactory = kafkaConsumerFactory;
            _logger = logger;
            _deadLetterExceptionHandler = deadLetterExceptionHandler;
            _transientExceptionHandler = transientExceptionHandler;
            _scopeFactory = scopeFactory;
            _eventProducerService = eventProducerService;

            _transientExceptionHandler.Topic = nameof(KafkaTopic.CernerPatientsAcquired) + "-Retry";
            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.CernerPatientsAcquired) + "-Error";
        }

        /// <summary>
        /// Creates the Census consumer for the CernerPatientsAcquired topic.
        /// </summary>
        protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, CensusConstants.ServiceName);

        protected override IConsumer<string, CernerPatientsAcquired> CreateConsumer()
        {
            var consumerConfig = new ConsumerConfig()
            {
                GroupId = CensusConstants.ServiceName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(consumerConfig);
        }

        /// <summary>
        /// Consumes one event, routes a failure to the retry or error topic, and commits it.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, CernerPatientsAcquired> consumer,
                                                       CancellationToken cancellationToken)
        {
            string facilityId = string.Empty;

            await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
            {
                var accounted = false;
                try
                {
                    await ProcessMessageAsync(result, consumeCancellationToken);
                    accounted = true;
                }
                catch (DeadLetterException ex)
                {
                    accounted = await DeadLetterCommit.AccountAsync(_deadLetterExceptionHandler.HandleException(result, ex, facilityId), consumer, result, _logger, consumeCancellationToken);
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
                catch (Exception ex) when (DatabaseTransientFailure.IsTransient(ex))
                {
                    _transientExceptionHandler.HandleException(result, new TransientException(ClassName + " Exception thrown: " + ex.Message, ex), facilityId);
                    accounted = true;
                }
                catch (Exception ex)
                {
                    accounted = await DeadLetterCommit.AccountAsync(_deadLetterExceptionHandler.HandleException(result, new DeadLetterException(ClassName + " Exception thrown: " + ex.Message), facilityId), consumer, result, _logger, consumeCancellationToken);
                }
                finally
                {
                    if (accounted && !consumeCancellationToken.IsCancellationRequested)
                        consumer.SafeCommit(result, _logger);
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, CernerPatientsAcquired> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                _logger.LogError(exception, "Error encountered in CernerPatientsAcquiredListener");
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

        public async Task ProcessMessageAsync(ConsumeResult<string, CernerPatientsAcquired> result, CancellationToken cancellationToken)
        {
            if (result.Message.Value == null)
            {
                throw new DeadLetterException($"{ClassName}: CernerPatientsAcquired event value segment missing");
            }

            var facilityId = KafkaIdentity.Facility(result.Message.Value.FacilityId, result.Message.Key);
            if (string.IsNullOrWhiteSpace(facilityId))
            {
                throw new DeadLetterException($"{ClassName}: CernerPatientsAcquired event is missing a facility id.");
            }

            _logger.LogDebug("Consuming Event (Facility = {FacilityId})", facilityId);

            using var scope = _scopeFactory.CreateScope();
            var cernerListService = scope.ServiceProvider.GetRequiredService<ICernerListService>();

            var dischargeEvents = await cernerListService.ProcessDischarges(facilityId, result.Message.Value, cancellationToken);

            if (dischargeEvents != null)
            {
                await _eventProducerService.ProduceEventsAsync(facilityId, dischargeEvents, cancellationToken);
            }

            var processedEvents = await cernerListService.ProcessAdmits(facilityId, result.Message.Value, cancellationToken);

            if (processedEvents != null)
            {
                await _eventProducerService.ProduceEventsAsync(facilityId, processedEvents, cancellationToken);
            }
        }
    }
}

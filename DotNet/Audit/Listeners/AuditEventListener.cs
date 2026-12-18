using Confluent.Kafka;
using LantanaGroup.Link.Audit.Application.Interfaces;
using LantanaGroup.Link.Audit.Infrastructure.Logging;
using LantanaGroup.Link.Audit.Settings;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;
using System.Diagnostics;
using System.Text;

namespace LantanaGroup.Link.Audit.Listeners
{
    public class AuditEventListener : KafkaListenerService<string, AuditEventMessage>
    {
        private readonly ILogger<AuditEventListener> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IKafkaConsumerFactory<string, AuditEventMessage> _kafkaConsumerFactory;
        private readonly IDeadLetterExceptionHandler<AuditEventListener, string, AuditEventMessage> _deadLetterExceptionHandler;
        private readonly ITransientExceptionHandler<AuditEventListener, string, AuditEventMessage> _transientExceptionHandler;

        public AuditEventListener(ILogger<AuditEventListener> logger, IServiceScopeFactory scopeFactory, IKafkaConsumerFactory<string,
            AuditEventMessage> kafkaConsumerFactory, IDeadLetterExceptionHandler<AuditEventListener, string, AuditEventMessage> deadLetterExceptionHandler,
            ITransientExceptionHandler<AuditEventListener, string, AuditEventMessage> transientExceptionHandler)
            : base(logger, nameof(KafkaTopic.AuditableEventOccurred))
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentNullException(nameof(kafkaConsumerFactory));
            _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentNullException(nameof(deadLetterExceptionHandler));
            _transientExceptionHandler = transientExceptionHandler ?? throw new ArgumentNullException(nameof(transientExceptionHandler));

            //configure deadletter exception handlers
            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.AuditableEventOccurred) + "-Error";

            //configure transient exception handler
            _transientExceptionHandler.Topic = nameof(KafkaTopic.AuditableEventOccurred) + "-Retry";
        }

        /// <summary>
        /// Creates the Audit consumer for the AuditableEventOccurred topic.
        /// </summary>
        protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, AuditConstants.ServiceName);

        protected override IConsumer<string, AuditEventMessage> CreateConsumer()
        {
            var config = new ConsumerConfig()
            {
                GroupId = AuditConstants.ServiceName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(config);
        }

        /// <summary>
        /// Consumes one audit event, stores it, and commits it; routes a failure to the retry or error topic.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, AuditEventMessage> consumer,
                                                       CancellationToken cancellationToken)
        {
            var result = consumer.Consume(cancellationToken);

            try
            {
                //process the audit event
                var _auditEventProcessor = _scopeFactory.CreateScope().ServiceProvider.GetRequiredService<IAuditEventProcessor>();
                _ = await _auditEventProcessor.ProcessAuditEvent(result, cancellationToken);

                //consume the result and offset
                consumer.Commit(result);
            }
            catch (DeadLetterException ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex);

                //TODO: may need to make dead letter exception handler accept nulls as that is a possibility for throwing a dead letter exception
                if (await DeadLetterCommit.AccountAsync(
                        _deadLetterExceptionHandler.HandleException(result, ex, result?.Message.Key),
                        consumer,
                        result,
                        _logger,
                        cancellationToken))
                {
                    consumer.SafeCommit(result, _logger);
                }
            }
            catch (TransientException ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error);
                Activity.Current?.AddException(ex);
                _transientExceptionHandler.HandleException(result, ex, result.Message.Key);
                consumer.Commit(result);
            }
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; the base class handles
        /// anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, AuditEventMessage> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            }

            Activity.Current?.SetStatus(ActivityStatusCode.Error);
            Activity.Current?.AddException(consumeException);
            _logger.LogConsumerException(nameof(KafkaTopic.AuditableEventOccurred),
                                         consumeException.Message.SanitizeForLog());

            var key = consumeException.ConsumerRecord?.Message?.Key;
            var facilityId = key != null ? Encoding.UTF8.GetString(key) : "";

            _deadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);

            var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
            var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
            consumer.SafeCommit(offsets, _logger);
            return Task.CompletedTask;
        }

    }
}

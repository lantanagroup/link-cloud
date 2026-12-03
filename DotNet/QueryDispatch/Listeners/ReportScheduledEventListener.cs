using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.QueryDispatch.Application.Interfaces;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Shared.Settings;
using QueryDispatch.Application.Settings;
using QueryDispatch.Domain.Managers;
using System.Text;

namespace LantanaGroup.Link.QueryDispatch.Listeners
{
    public class ReportScheduledEventListener : KafkaListenerService<string, ReportScheduledValue>
    {
        private readonly ILogger<ReportScheduledEventListener> _logger;
        private readonly IKafkaConsumerFactory<string, ReportScheduledValue> _kafkaConsumerFactory;
        private readonly IQueryDispatchFactory _queryDispatchFactory;
        private readonly IProducer<string, AuditEventMessage> _auditProducer;
        private readonly IDeadLetterExceptionHandler<ReportScheduledEventListener, string, ReportScheduledValue> _deadLetterExceptionHandler;
        private readonly IDeadLetterExceptionHandler<ReportScheduledEventListener, string, string> _consumeResultDeadLetterExceptionHandler;
        private readonly IServiceScopeFactory _serviceScopeFactory;

        public ReportScheduledEventListener(
            ILogger<ReportScheduledEventListener> logger,
            IKafkaConsumerFactory<string, ReportScheduledValue> kafkaConsumerFactory,
            IQueryDispatchFactory queryDispatchFactory,
            IProducer<string, AuditEventMessage> auditProducer,
            IDeadLetterExceptionHandler<ReportScheduledEventListener, string, ReportScheduledValue> deadLetterExceptionHandler,
            IDeadLetterExceptionHandler<ReportScheduledEventListener, string, string> consumeResultDeadLetterExceptionHandler,
            IServiceScopeFactory serviceScopeFactory)
            : base(logger, nameof(KafkaTopic.ReportScheduled))
        {
            _logger = logger;
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _queryDispatchFactory = queryDispatchFactory;
            _auditProducer = auditProducer;
            _deadLetterExceptionHandler = deadLetterExceptionHandler;
            _consumeResultDeadLetterExceptionHandler = consumeResultDeadLetterExceptionHandler;
            _serviceScopeFactory = serviceScopeFactory;

            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.ReportScheduled) + "-Error";

            _consumeResultDeadLetterExceptionHandler.Topic = nameof(KafkaTopic.ReportScheduled) + "-Error";
        }

        /// <summary>
        /// Creates the consumer for the ReportScheduled topic.
        /// </summary>
        protected override IConsumer<string, ReportScheduledValue> CreateConsumer()
        {
            var config = new ConsumerConfig()
            {
                GroupId = QueryDispatchConstants.ServiceName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(config);
        }

        /// <summary>
        /// Consumes one report-scheduled event and creates or updates the facility's scheduled report.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, ReportScheduledValue> consumer,
                                                       CancellationToken cancellationToken)
        {
            ConsumeResult<string, ReportScheduledValue>? consumeResult;

            await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
            {
                consumeResult = result;

                try
                {
                    using var scope = _serviceScopeFactory.CreateScope();

                    var scheduledReportMgr = scope.ServiceProvider.GetRequiredService<IScheduledReportManager>();

                    var scheduledReportRepo = scope.ServiceProvider.GetRequiredService<IBaseEntityRepository<ScheduledReportEntity>>();

                    ReportScheduledValue value = consumeResult.Message.Value;

                    if (consumeResult == null
                    || string.IsNullOrWhiteSpace(consumeResult.Message.Key)
                    || !value.IsValid())
                    {
                        throw new DeadLetterException("Invalid Report Scheduled event");
                    }

                    var reportTrackingId = value.ReportTrackingId?.ToString();

                    string key = consumeResult.Message.Key;

                    var startDate = value.StartDate.UtcDateTime;
                    var endDate = value.EndDate.UtcDateTime;
                    var frequency = value.Frequency;

                    _logger.LogInformation("Consumed Event for: Facility '{FacilityId}' has a report type of " +
                                           "'{ReportType}' with a report period of {startDate} to {endDate}",
                                           key.SanitizeForLog(),
                                           string.Join(", ", value.ReportTypes ?? []).SanitizeForLog(),
                                           startDate,
                                           endDate);

                    var existingRecord = await scheduledReportRepo.FirstOrDefaultAsync(x => x.FacilityId == key, consumeCancellationToken);

                    if (existingRecord != null)
                    {
                        _logger.LogInformation("Facility {facilityId} found", key.SanitizeForLog());

                        ScheduledReportEntity scheduledReport = _queryDispatchFactory.CreateScheduledReport(key, value.ReportTypes, frequency, startDate, endDate, reportTrackingId);
                        await scheduledReportMgr.UpdateScheduledReport(existingRecord, scheduledReport, consumeCancellationToken);
                    }
                    else
                    {
                        ScheduledReportEntity scheduledReport = _queryDispatchFactory.CreateScheduledReport(key, value.ReportTypes, frequency, startDate, endDate, reportTrackingId);
                        await scheduledReportMgr.createScheduledReport(scheduledReport, consumeCancellationToken);
                    }

                    consumer.Commit(consumeResult);

                }
                catch (DeadLetterException ex)
                {
                    _deadLetterExceptionHandler.HandleException(consumeResult, ex, consumeResult.Key);
                    consumer.Commit(consumeResult);
                }
                catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process Report Scheduled event");

                    var auditValue = new AuditEventMessage
                    {
                        FacilityId = consumeResult.Message.Key,
                        Action = AuditEventType.Query,
                        ServiceName = "QueryDispatch",
                        EventDate = DateTime.UtcNow,
                        Notes = $"Report Scheduled event processing failure \nException Message: {ex}",
                    };

                    ProduceAuditEvent(auditValue, consumeResult.Message.Headers);

                    _deadLetterExceptionHandler.HandleException(consumeResult, new DeadLetterException("Query Dispatch Exception thrown: " + ex.Message, ex), consumeResult.Message.Key);

                    consumer.Commit(consumeResult);
                }

            }, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; the base class handles
        /// anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, ReportScheduledValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            }

            _logger.LogError(consumeException,
                             "Error consuming message for topics: [{Topics}] at {Timestamp}",
                             string.Join(", ", consumer.Subscription),
                             DateTime.UtcNow);

            var facilityId = GetFacilityIdFromHeader(consumeException.ConsumerRecord.Message.Headers);

            _deadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);

            var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
            var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
            consumer.SafeCommit(offsets, _logger);
            return Task.CompletedTask;
        }

        private static string GetFacilityIdFromHeader(Headers headers)
        {
            string facilityId = string.Empty;

            if (headers.TryGetLastBytes(KafkaConstants.HeaderConstants.ExceptionFacilityId, out var facilityIdBytes))
            {
                facilityId = Encoding.UTF8.GetString(facilityIdBytes);
            }

            return facilityId;
        }

        private void ProduceAuditEvent(AuditEventMessage auditEvent, Headers headers)
        {
            _auditProducer.Produce(nameof(KafkaTopic.AuditableEventOccurred), new Message<string, AuditEventMessage>
            {
                Value = auditEvent,
                Headers = headers
            });

        }
    }
}
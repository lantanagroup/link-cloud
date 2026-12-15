using AngleSharp.Css.Dom;
using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.QueryDispatch.Application.Interfaces;
using LantanaGroup.Link.QueryDispatch.Application.Models;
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
using QueryDispatch.Application.Settings;
using QueryDispatch.Domain.Managers;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace LantanaGroup.Link.QueryDispatch.Listeners
{
    public class PatientEventListener : KafkaListenerService<string, PatientEventValue>
    {
        private readonly ILogger<PatientEventListener> _logger;
        private readonly IKafkaConsumerFactory<string, PatientEventValue> _kafkaConsumerFactory;
        private readonly IQueryDispatchFactory _queryDispatchFactory;
        private readonly ITransientExceptionHandler<PatientEventListener, string, PatientEventValue> _transientExceptionHandler;
        private readonly IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue> _deadLetterExceptionHandler;
        private readonly IDeadLetterExceptionHandler<PatientEventListener, string, string> _consumeResultDeadLetterExceptionHandler;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly IProducer<string, AuditEventMessage> _producer;

        public PatientEventListener(
            ILogger<PatientEventListener> logger,
            IKafkaConsumerFactory<string, PatientEventValue> kafkaConsumerFactory,
            IQueryDispatchFactory queryDispatchFactory,
            IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue> deadLetterExceptionHandler,
            IDeadLetterExceptionHandler<PatientEventListener, string, string> consumeResultDeadLetterExceptionHandler,
            ITransientExceptionHandler<PatientEventListener, string, PatientEventValue> transientExceptionHandler,
            IServiceScopeFactory serviceScopeFactory
,
            IProducer<string, AuditEventMessage> producer)
            : base(logger, nameof(KafkaTopic.PatientEvent))
        {
            _logger = logger;
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _queryDispatchFactory = queryDispatchFactory;
            _serviceScopeFactory = serviceScopeFactory;
            _deadLetterExceptionHandler = deadLetterExceptionHandler;
            _transientExceptionHandler = transientExceptionHandler;
            _consumeResultDeadLetterExceptionHandler = consumeResultDeadLetterExceptionHandler;

            _transientExceptionHandler.Topic = nameof(KafkaTopic.PatientEvent) + "-Retry";

            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.PatientEvent) + "-Error";

            _consumeResultDeadLetterExceptionHandler.Topic = nameof(KafkaTopic.PatientEvent) + "-Error";
            _producer = producer ?? throw new ArgumentException(nameof(producer));
        }

        /// <summary>
        /// Creates the consumer for the PatientEvent topic.
        /// </summary>
        protected override IConsumer<string, PatientEventValue> CreateConsumer()
        {
            var config = new ConsumerConfig()
            {
                GroupId = QueryDispatchConstants.ServiceName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(config);
        }

        /// <summary>
        /// Consumes one patient event and, for a discharge, creates its patient dispatch.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, PatientEventValue> consumer,
                                                       CancellationToken cancellationToken)
        {
            ConsumeResult<string, PatientEventValue>? consumeResult;

            await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
            {
                consumeResult = result;

                try
                {
                    using var scope = _serviceScopeFactory.CreateScope();
                    var patientDispatchMgr = scope.ServiceProvider.GetRequiredService<IPatientDispatchManager>();
                    var scheduledReportRepository = scope.ServiceProvider.GetRequiredService<IBaseEntityRepository<ScheduledReportEntity>>();
                    var queryDispatchConfigurationRepo = scope.ServiceProvider.GetRequiredService<IBaseEntityRepository<QueryDispatchConfigurationEntity>>();

                    if (consumeResult == null || consumeResult.Key == null || !consumeResult.Value.IsValid())
                    {
                        throw new DeadLetterException("Invalid Patient Event");
                    }

                    PatientEventValue value = consumeResult.Message.Value;

                    if (value.EventType != PatientEvents.Discharge.ToString())
                    {
                        _logger.LogInformation("Patient {PatientId} has event type of {EventType}. Ignoring.", HtmlInputSanitizer.Sanitize(value.PatientId), HtmlInputSanitizer.Sanitize(value.EventType));
                        consumer.Commit(consumeResult);
                        return;
                    }

                    string correlationId = string.Empty;

                    if (consumeResult.Message.Headers.TryGetLastBytes("X-Correlation-Id", out var headerValue))
                    {
                        correlationId = System.Text.Encoding.UTF8.GetString(headerValue);
                    }
                    else
                    {
                        throw new DeadLetterException("Correlation Id missing");
                    }

                    _logger.LogInformation("Consumed Patient Event for: Facility '{FacilityId}'. PatientId '{PatientId}' with a event type of {EventType}", HtmlInputSanitizer.Sanitize(consumeResult.Message.Key), HtmlInputSanitizer.Sanitize(value.PatientId), HtmlInputSanitizer.Sanitize(value.EventType));

                    //ScheduledReportEntity scheduledReport = getScheduledReportQuery.Execute(consumeResult.Message.Key);
                    var scheduledReport = await scheduledReportRepository.FirstOrDefaultAsync(x => x.FacilityId == consumeResult.Message.Key, consumeCancellationToken);

                    if (scheduledReport == null)
                    {
                        throw new TransientException("PatientEventListener: scheduleReport is null.");
                    }

                    var now = DateTime.UtcNow;
                    scheduledReport.ReportPeriods = scheduledReport.ReportPeriods.Where(r => r.StartDate <= now && r.EndDate >= now).ToList();

                    // QueryDispatchConfigurationEntity dispatchSchedule = await queryDispatchConfigurationQuery.Execute(consumeResult.Message.Key);
                    QueryDispatchConfigurationEntity dispatchSchedule = await queryDispatchConfigurationRepo.FirstOrDefaultAsync(x => x.FacilityId == consumeResult.Message.Key, consumeCancellationToken);

                    if (dispatchSchedule == null)
                    {
                        throw new TransientException($"Query dispatch configuration missing for facility {HtmlInputSanitizer.Sanitize(consumeResult.Message.Key)}");
                    }

                    DispatchSchedule dischargeDispatchSchedule = dispatchSchedule.DispatchSchedules.FirstOrDefault(x => x.Event == QueryDispatchConstants.EventType.Discharge);

                    if (dischargeDispatchSchedule == null)
                    {
                        throw new TransientException($"'Discharge' query dispatch configuration missing for facility {HtmlInputSanitizer.Sanitize(consumeResult.Message.Key)}");
                    }

                    PatientDispatchEntity patientDispatch = _queryDispatchFactory.CreatePatientDispatch(consumeResult.Message.Key, value.PatientId, value.EventType, correlationId, scheduledReport, dischargeDispatchSchedule);

                    if (patientDispatch.ScheduledReportPeriods == null || patientDispatch.ScheduledReportPeriods.Count == 0)
                    {
                        throw new TransientException($"No active scheduled report periods found for facility {HtmlInputSanitizer.Sanitize(consumeResult.Message.Key)}");
                    }

                    await patientDispatchMgr.createPatientDispatch(patientDispatch, consumeCancellationToken);

                    consumer.Commit(consumeResult);
                }
                catch (DeadLetterException ex)
                {
                    _deadLetterExceptionHandler.HandleException(consumeResult, ex, HtmlInputSanitizer.Sanitize(consumeResult.Key));
                    consumer.Commit(consumeResult);
                }
                catch (TransientException ex)
                {
                    _transientExceptionHandler.HandleException(consumeResult, ex, HtmlInputSanitizer.Sanitize(consumeResult.Key));
                    consumer.Commit(consumeResult);
                }
                catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process Patient Event");

                    var auditValue = new AuditEventMessage
                    {
                        FacilityId = consumeResult.Message.Key,
                        Action = AuditEventType.Query,
                        ServiceName = "QueryDispatch",
                        EventDate = DateTime.UtcNow,
                        Notes = $"Patient Event processing failure \nException Message: {ex}",
                    };

                    ProduceAuditEvent(auditValue, consumeResult.Message.Headers);

                    _deadLetterExceptionHandler.HandleException(consumeResult, new DeadLetterException("Query Dispatch Exception thrown: " + ex.Message, ex), consumeResult.Message.Key);
                    consumer.Commit();

                    //continue;
                }

            }, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits; the base class handles anything
        /// else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, PatientEventValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            }

            var key = consumeException.ConsumerRecord?.Message?.Key;
            var facilityId = key != null ? Encoding.UTF8.GetString(key) : "";

            _consumeResultDeadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);

            consumer.SafeCommit(_logger);
            return Task.CompletedTask;
        }

        private void ProduceAuditEvent(AuditEventMessage auditValue, Headers headers)
        {

            _producer.Produce(nameof(KafkaTopic.AuditableEventOccurred), new Message<string, AuditEventMessage>
            {
                Value = auditValue,
                Headers = headers
            });

        }
    }
}

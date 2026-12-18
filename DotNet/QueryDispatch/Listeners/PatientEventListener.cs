using AngleSharp.Css.Dom;
using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.QueryDispatch.Application.Interfaces;
using LantanaGroup.Link.QueryDispatch.Application.Models;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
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

        public PatientEventListener(
            ILogger<PatientEventListener> logger,
            IKafkaConsumerFactory<string, PatientEventValue> kafkaConsumerFactory,
            IQueryDispatchFactory queryDispatchFactory,
            IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue> deadLetterExceptionHandler,
            IDeadLetterExceptionHandler<PatientEventListener, string, string> consumeResultDeadLetterExceptionHandler,
            ITransientExceptionHandler<PatientEventListener, string, PatientEventValue> transientExceptionHandler,
            IServiceScopeFactory serviceScopeFactory)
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
        }

        /// <summary>
        /// Creates the consumer for the PatientEvent topic.
        /// </summary>
        protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, QueryDispatchConstants.ServiceName);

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
                string facilityId = string.Empty;

                try
                {
                    using var scope = _serviceScopeFactory.CreateScope();
                    var patientDispatchMgr = scope.ServiceProvider.GetRequiredService<IPatientDispatchManager>();
                    var scheduledReportRepository = scope.ServiceProvider.GetRequiredService<IBaseEntityRepository<ScheduledReportEntity>>();
                    var queryDispatchConfigurationRepo = scope.ServiceProvider.GetRequiredService<IBaseEntityRepository<QueryDispatchConfigurationEntity>>();

                    if (consumeResult == null || consumeResult.Value == null || !consumeResult.Value.IsValid())
                    {
                        throw new DeadLetterException("Invalid Patient Event");
                    }

                    PatientEventValue value = consumeResult.Message.Value;
                    facilityId = KafkaIdentity.Facility(value.FacilityId, consumeResult.Message.Key) ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(facilityId))
                    {
                        throw new DeadLetterException("Invalid Patient Event");
                    }

                    var resolvedPatientId = KafkaIdentity.Patient(value.PatientId, facilityId);
                    if (!string.IsNullOrWhiteSpace(resolvedPatientId))
                    {
                        value.PatientId = resolvedPatientId;
                    }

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

                    _logger.LogInformation("Consumed Patient Event for: Facility '{FacilityId}'. PatientId '{PatientId}' with a event type of {EventType}", HtmlInputSanitizer.Sanitize(facilityId), HtmlInputSanitizer.Sanitize(value.PatientId), HtmlInputSanitizer.Sanitize(value.EventType));

                    //ScheduledReportEntity scheduledReport = getScheduledReportQuery.Execute(facilityId);
                    var scheduledReport = await scheduledReportRepository.FirstOrDefaultAsync(x => x.FacilityId == facilityId, consumeCancellationToken);

                    if (scheduledReport == null)
                    {
                        throw new TransientException("PatientEventListener: scheduleReport is null.");
                    }

                    var now = DateTime.UtcNow;
                    scheduledReport.ReportPeriods = scheduledReport.ReportPeriods.Where(r => r.StartDate <= now && r.EndDate >= now).ToList();

                    // QueryDispatchConfigurationEntity dispatchSchedule = await queryDispatchConfigurationQuery.Execute(facilityId);
                    QueryDispatchConfigurationEntity dispatchSchedule = await queryDispatchConfigurationRepo.FirstOrDefaultAsync(x => x.FacilityId == facilityId, consumeCancellationToken);

                    if (dispatchSchedule == null)
                    {
                        throw new TransientException($"Query dispatch configuration missing for facility {HtmlInputSanitizer.Sanitize(facilityId)}");
                    }

                    DispatchSchedule dischargeDispatchSchedule = dispatchSchedule.DispatchSchedules.FirstOrDefault(x => x.Event == QueryDispatchConstants.EventType.Discharge);

                    if (dischargeDispatchSchedule == null)
                    {
                        throw new TransientException($"'Discharge' query dispatch configuration missing for facility {HtmlInputSanitizer.Sanitize(facilityId)}");
                    }

                    PatientDispatchEntity patientDispatch = _queryDispatchFactory.CreatePatientDispatch(consumeResult.Message.Key, value.PatientId, value.EventType, correlationId, scheduledReport, dischargeDispatchSchedule);

                    if (patientDispatch.ScheduledReportPeriods == null || patientDispatch.ScheduledReportPeriods.Count == 0)
                    {
                        throw new TransientException($"No active scheduled report periods found for facility {HtmlInputSanitizer.Sanitize(facilityId)}");
                    }

                    await patientDispatchMgr.createPatientDispatch(patientDispatch, consumeCancellationToken);

                    consumer.Commit(consumeResult);
                }
                catch (DeadLetterException ex)
                {
                    if (await DeadLetterCommit.AccountAsync(
                            _deadLetterExceptionHandler.HandleException(consumeResult, ex, HtmlInputSanitizer.Sanitize(string.IsNullOrWhiteSpace(facilityId) ? (KafkaIdentity.Facility(consumeResult?.Message?.Value?.FacilityId, consumeResult?.Message?.Key) ?? string.Empty) : facilityId)),
                            consumer, consumeResult, _logger, consumeCancellationToken))
                    {
                        consumer.SafeCommit(consumeResult, _logger);
                    }
                }
                catch (TransientException ex)
                {
                    _transientExceptionHandler.HandleException(consumeResult, ex, HtmlInputSanitizer.Sanitize(string.IsNullOrWhiteSpace(facilityId) ? (KafkaIdentity.Facility(consumeResult?.Message?.Value?.FacilityId, consumeResult?.Message?.Key) ?? string.Empty) : facilityId));
                    consumer.Commit(consumeResult);
                }
                catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to process Patient Event");

                    if (await DeadLetterCommit.AccountAsync(
                            _deadLetterExceptionHandler.HandleException(consumeResult, new DeadLetterException("Query Dispatch Exception thrown: " + ex.Message, ex), string.IsNullOrWhiteSpace(facilityId) ? (KafkaIdentity.Facility(consumeResult?.Message?.Value?.FacilityId, consumeResult?.Message?.Key) ?? string.Empty) : facilityId),
                            consumer, consumeResult, _logger, consumeCancellationToken))
                    {
                        consumer.SafeCommit(_logger);
                    }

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
    }
}

using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using SubmissionStatus = LantanaGroup.Link.Report.Domain.Enums.SubmissionStatus;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using System.Text;

namespace LantanaGroup.Link.Report.Listeners
{
    public class PatientEventListener : KafkaListenerService<string, PatientEventValue>
    {
        private readonly ILogger<PatientEventListener> _logger;
        private readonly IKafkaConsumerFactory<string, PatientEventValue> _kafkaConsumerFactory;
        private readonly ITransientExceptionHandler<PatientEventListener, string, PatientEventValue> _transientExceptionHandler;
        private readonly IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue> _deadLetterExceptionHandler;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ServiceInformation _serviceInformation;

        private readonly IExceptionLogger<PatientEventListener> _exceptionLogger;

        private string Name => this.GetType().Name;

        public PatientEventListener(
            ILogger<PatientEventListener> logger,
            IKafkaConsumerFactory<string, PatientEventValue> kafkaConsumerFactory,
            ITransientExceptionHandler<PatientEventListener, string, PatientEventValue> transientExceptionHandler,
            IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue> deadLetterExceptionHandler,
            IExceptionLogger<PatientEventListener> exceptionLogger,
            IServiceScopeFactory serviceScopeFactory, ServiceInformation serviceInformation)
            : base(logger, nameof(KafkaTopic.PatientEvent))
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _serviceScopeFactory = serviceScopeFactory;
            _serviceInformation = serviceInformation;

            _transientExceptionHandler = transientExceptionHandler ?? throw new ArgumentException(nameof(transientExceptionHandler));
            _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentException(nameof(deadLetterExceptionHandler));

            _transientExceptionHandler.Topic = KafkaTopic.PatientEventRetry.GetStringValue();
            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.PatientEvent) + "-Error";
            _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
        }

        /// <summary>
        /// Creates the Report consumer for the PatientEvent topic.
        /// </summary>
        protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, _serviceInformation.ServiceConfigName);

        protected override IConsumer<string, PatientEventValue> CreateConsumer()
        {
            var consumerConfig = new ConsumerConfig()
            {
                GroupId = _serviceInformation.ServiceConfigName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(consumerConfig);
        }

        /// <summary>
        /// Consumes one message and hands it to the listener's message handling.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, PatientEventValue> consumer,
                                                       CancellationToken cancellationToken)
        {
            await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
            {
                if (await ProcessMessageAsync(result, consumeCancellationToken))
                {
                    consumer.SafeCommit(result, _logger);
                }
                else
                {
                    await DeadLetterCommit.RewindAsync(consumer, result, _logger, consumeCancellationToken);
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, PatientEventValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                _exceptionLogger.Handle(exception, "Error encountered in PatientEventListener", LogLevel.Error);
                return Task.CompletedTask;
            }

            _exceptionLogger.Handle(consumeException,
                                    "Error consuming message for topics",
                                    LogLevel.Error,
                                    string.Empty,
                                    new { Topics = string.Join(", ", consumer.Subscription) });

            var facilityId = GetFacilityIdFromHeader(consumeException.ConsumerRecord.Message.Headers);
            _deadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);

            var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
            var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
            consumer.SafeCommit(offsets, _logger);
            return Task.CompletedTask;
        }

        public async Task<bool> ProcessMessageAsync(ConsumeResult<string, PatientEventValue>? result, CancellationToken cancellationToken)
        {
            if (result == null)
            {
                _logger.LogWarning("Null PatientEvent consumer result found");
                return true;
            }

            using var metricsMode = MetricsModeScope.Begin(KafkaHeaderHelper.IsPerformanceMode(result.Message?.Headers));
            string facilityId = KafkaIdentity.Facility(result.Message.Value?.FacilityId, result.Message.Key) ?? string.Empty;

            try
            {
                if (result == null)
                {
                    return true;
                }

                using var scope = _serviceScopeFactory.CreateScope();
                var reportEntryManager = scope.ServiceProvider.GetRequiredService<IReportEntryManager>();
                var reportScheduledManager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

                var value = result.Message.Value;

                if (string.IsNullOrWhiteSpace(facilityId) || value == null)
                {
                    throw new DeadLetterException("Invalid Patient Event");
                }

                var resolvedPatientId = KafkaIdentity.Patient(value.PatientId, result.Message.Key);
                if (!string.IsNullOrWhiteSpace(resolvedPatientId))
                {
                    value.PatientId = resolvedPatientId;
                }

                if (await PipelineAbortSkip.ShouldSkipAsync(
                        scope.ServiceProvider, _logger, Name, facilityId, reportId: null, cancellationToken))
                    return true;

                if (value.EventType != PatientEvents.Admit.ToString() && value.EventType != PatientEvents.Discharge.ToString())
                {
                    _logger.LogDebug("Patient {PatientId} has event type of {EventType}. Ignoring.", HtmlInputSanitizer.Sanitize(value.PatientId), HtmlInputSanitizer.Sanitize(value.EventType));
                    return true;
                }

                _logger.LogDebug("Consuming {EventType} PatientEvent (FacilityId: {facilityId}, PatientId: {PatientId})", HtmlInputSanitizer.Sanitize(value.EventType), HtmlInputSanitizer.Sanitize(facilityId), HtmlInputSanitizer.Sanitize(value.PatientId));

                var scheduledReports = await reportScheduledManager.FindAsync(x => x.FacilityId == facilityId && x.EndOfReportPeriodJobHasRun == false, cancellationToken);

                if (scheduledReports == null || !scheduledReports.Any())
                {
                    throw new TransientException($"No Scheduled Reports found for facilityId: {facilityId}");
                }

                var newEntries = new List<ReportEntryModel>();
                var entriesToUpdate = new List<ReportEntryModel>();

                foreach (var scheduledReport in scheduledReports)
                {
                    if (await PipelineAbortSkip.ShouldSkipAsync(
                            scope.ServiceProvider, _logger, Name, facilityId, scheduledReport.Id.ToString(), cancellationToken))
                        continue;

                    var entry = await reportEntryManager.GetOrCreateAsync(new ReportEntryModel
                    {
                        PatientId = value.PatientId,
                        FacilityId = scheduledReport.FacilityId,
                        CreateDate = DateTime.Now,
                        ReportingStatus = ReportingStatus.PatientIdentified,
                        ReportScheduleId = scheduledReport.Id
                    }, cancellationToken);

                    foreach (var reportType in scheduledReport.ReportTypes)
                    {
                        var measureReportEntry = entry.MeasureReports.Where(x => x.ReportType == reportType).FirstOrDefault();

                        if (measureReportEntry != null)
                        {
                            continue;
                        }

                        entry.MeasureReports.Add(new EntryMeasureReportModel()
                        {
                            ReportType = reportType
                        });

                        await reportEntryManager.UpdateAsync(entry, cancellationToken);
                    }
                }

                if (newEntries.Count > 0)
                {
                    await reportEntryManager.AddRangeAsync(newEntries, cancellationToken);
                }

                foreach (var entryToUpdate in entriesToUpdate)
                {
                    await reportEntryManager.UpdateAsync(entryToUpdate, cancellationToken);
                }
            }
            catch (DeadLetterException ex)
            {
                return _deadLetterExceptionHandler.HandleException(result, ex, facilityId);
            }
            catch (TransientException ex)
            {
                _transientExceptionHandler.HandleException(result, ex, facilityId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return _deadLetterExceptionHandler.HandleException(result, new DeadLetterException("Report - PatientEvent Exception thrown: " + ex.Message), facilityId);
            }

            return true;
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
    }
}

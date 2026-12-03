using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using System.Text;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using SubmissionStatus = LantanaGroup.Link.Report.Domain.Enums.SubmissionStatus;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Report.Listeners
{
    public class ValidationCompleteListener : KafkaListenerService<string, ValidationCompleteValue>
    {
        private readonly ILogger<ValidationCompleteListener> _logger;
        private readonly IKafkaConsumerFactory<string, ValidationCompleteValue> _kafkaConsumerFactory;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ServiceInformation _serviceInformation;
        private readonly ITransientExceptionHandler<ValidationCompleteListener, string, ValidationCompleteValue> _transientExceptionHandler;
        private readonly IDeadLetterExceptionHandler<ValidationCompleteListener, string, ValidationCompleteValue> _deadLetterExceptionHandler;
        private readonly SubmitPayloadProducer _submitPayloadProducer;

        private readonly IExceptionLogger<ValidationCompleteListener> _exceptionLogger;

        public ValidationCompleteListener(
            ILogger<ValidationCompleteListener> logger,
            IKafkaConsumerFactory<string, ValidationCompleteValue> kafkaConsumerFactory,
            ITransientExceptionHandler<ValidationCompleteListener, string, ValidationCompleteValue> transientExceptionHandler,
            IDeadLetterExceptionHandler<ValidationCompleteListener, string, ValidationCompleteValue> deadLetterExceptionHandler,
            SubmitPayloadProducer submitPayloadProducer,
            IServiceScopeFactory serviceScopeFactory,
            ServiceInformation serviceInformation,
            BlobStorageService blobStorageService,
            IExceptionLogger<ValidationCompleteListener> exceptionLogger)
            : base(logger, nameof(KafkaTopic.ValidationComplete))
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _serviceScopeFactory = serviceScopeFactory;
            _serviceInformation = serviceInformation;
            _submitPayloadProducer = submitPayloadProducer;
            _transientExceptionHandler = transientExceptionHandler ?? throw new ArgumentException(nameof(transientExceptionHandler));
            _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentException(nameof(deadLetterExceptionHandler));

            _transientExceptionHandler.Topic = nameof(KafkaTopic.ValidationComplete) + "-Retry";
            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.ValidationComplete) + "-Error";
            _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
        }

        /// <summary>
        /// Creates the Report consumer for the ValidationComplete topic.
        /// </summary>
        protected override IConsumer<string, ValidationCompleteValue> CreateConsumer()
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
        protected override async Task ConsumeOnceAsync(IConsumer<string, ValidationCompleteValue> consumer,
                                                       CancellationToken cancellationToken)
        {
            var facilityId = string.Empty;

            await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
            {
                if (result == null)
                {
                    throw new DeadLetterException($"Received null message from topic '{nameof(KafkaTopic.ValidationComplete)}'.");
                }

                facilityId = result.Message.Key;
                try
                {
                    await ProcessMessageAsync(result, consumeCancellationToken);
                    consumer.SafeCommit(result, _logger);
                }
                catch (DeadLetterException ex)
                {
                    _deadLetterExceptionHandler.HandleException(result, ex, facilityId);
                    consumer.SafeCommit(result, _logger);
                }
                catch (TransientException ex)
                {
                    _transientExceptionHandler.HandleException(result, ex, facilityId);
                    consumer.SafeCommit(result, _logger);
                }
                catch (TimeoutException ex)
                {
                    var exceptionMessage = $"Timeout exception encountered on {DateTime.UtcNow} for topics: [{string.Join(", ", consumer.Subscription)}] at offset: {result.TopicPartitionOffset}";
                    var transientException = new TransientException(exceptionMessage, ex);
                    _transientExceptionHandler.HandleException(result, transientException, facilityId);
                    consumer.SafeCommit(result, _logger);
                }
                catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _transientExceptionHandler.HandleException(result, ex, facilityId);
                    consumer.SafeCommit(result, _logger);
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<string, ValidationCompleteValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                _exceptionLogger.Handle(exception, "Error encountered in ValidationCompleteListener", LogLevel.Error);
                return Task.CompletedTask;
            }

            var facilityId = GetFacilityIdFromHeader(consumeException.ConsumerRecord.Message.Headers);
            _deadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);

            var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
            var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
            consumer.SafeCommit(offsets, _logger);
            return Task.CompletedTask;
        }

        public async Task ProcessMessageAsync(ConsumeResult<string, ValidationCompleteValue> result, CancellationToken cancellationToken)
        {
            using var metricsMode = MetricsModeScope.Begin(KafkaHeaderHelper.IsPerformanceMode(result.Message?.Headers));
            using var scope = _serviceScopeFactory.CreateScope();
            var reportScheduledManager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
            var reportEntryManager = scope.ServiceProvider.GetRequiredService<IReportEntryManager>();

            var facilityId = result.Message.Key;
            var value = result.Message.Value;
            var reportId = Guid.Parse(value.ReportTrackingId);

            if (await PipelineAbortSkip.ShouldSkipAsync(
                    scope.ServiceProvider, _logger, nameof(ValidationCompleteListener), facilityId, value.ReportTrackingId, cancellationToken))
                return;

            var schedule = await reportScheduledManager.SingleOrDefaultAsync(s => s.Id == reportId, cancellationToken);

            if (schedule == null)
            {
                throw new DeadLetterException($"No scheduled report record was found (ReportId = {reportId}, FacilityId = {facilityId}).");
            }

            if (!result.Message.Headers.TryGetLastBytes("X-Correlation-Id", out var headerValue))
            {
                throw new DeadLetterException($"Received message without correlation ID (ReportId = {reportId}, FacilityId = {facilityId}).");
            }

            _logger.LogDebug("Consuming ValidationComplete (Facility = {FacilityId}, PatientId = {PatientId}, ReportScheduleId = {ReportScheduleId})", facilityId, value.PatientId, reportId);

            var correlationIdStr = Encoding.UTF8.GetString(headerValue);
            var reportEntry = await reportEntryManager.GetEntry(schedule.Id, value.PatientId, cancellationToken);

            if (reportEntry == null)
            {
                throw new DeadLetterException($"No patient report entry records were found (ReportId = {schedule.Id}, FacilityId = {facilityId})");
            }

            // Validation is the sole writer of the pre-qualification OperationOutcome
            // (pre-qualification.write-pre-qual-operation-outcome). Report only records
            // the validation result and forwards the patient payload for submission.
            reportEntry.ReportingStatus = value.IsValid ? ReportingStatus.PassedValidation : ReportingStatus.FailedValidation;

            if (schedule.EnableSubmission)
            {
                reportEntry.SubmissionStatus = SubmissionStatus.Submitting;
                await reportEntryManager.UpdateAsync(reportEntry, cancellationToken);
                
                await _submitPayloadProducer.Produce(schedule, PayloadType.MeasureReportSubmissionEntry,
                    value.PatientId, correlationIdStr, reportEntry.AggregateReportUri, KafkaHeaderHelper.GetMetricsMode(result.Message.Headers));
            }
            else
            {
                reportEntry.SubmissionStatus = SubmissionStatus.NotSubmitted;
                await reportEntryManager.UpdateAsync(reportEntry, cancellationToken);

                // The per-patient SubmitPayload we just skipped is normally what drives report
                // completion: it comes back as PayloadSubmitted, and PayloadSubmittedListener
                // calls ReportManifestProducer.Produce after each patient. With submission
                // bypassed that event never exists, and the other callers cannot stand in for
                // it -- MeasureReportGeneratedListener runs before validation, and an ad-hoc
                // report never schedules EndOfReportPeriodJob. Without this call the manifest
                // is never written to internal/ and the schedule sits at its pre-report status
                // forever.
                //
                // Produce is gated on EndOfReportPeriodJobHasRun and AreAllEntriesCompleteAsync,
                // so it is a no-op on every patient but the last, exactly as on the submitting
                // path.
                var reportManifestProducer = scope.ServiceProvider.GetRequiredService<ReportManifestProducer>();
                await reportManifestProducer.Produce(schedule, correlationIdStr, cancellationToken);
            }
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
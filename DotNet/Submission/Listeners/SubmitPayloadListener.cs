using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Interfaces;
using LantanaGroup.Link.Submission.KafkaProducers;
using LantanaGroup.Link.Submission.Settings;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Submission.Listeners
{
    public class SubmitPayloadListener : KafkaListenerService<SubmitPayloadKey, SubmitPayloadValue>
    {
        private const string TopicName = nameof(KafkaTopic.SubmitPayload);

        private readonly ILogger<SubmitPayloadListener> _logger;
        private readonly IConsumer<SubmitPayloadKey, SubmitPayloadValue> _consumer;
        private readonly ITransientExceptionHandler<SubmitPayloadListener, SubmitPayloadKey, SubmitPayloadValue> _transientExceptionHandler;
        private readonly IDeadLetterExceptionHandler<SubmitPayloadListener, SubmitPayloadKey, SubmitPayloadValue> _deadLetterExceptionHandler;
        private readonly IStorageService _blobStorageService;
        private readonly ISubmissionServiceMetrics _metrics;
        private readonly PayloadSubmittedProducer _payloadSubmittedProducer;
        private readonly SubmissionPatientStatusPublisher _patientStatus;
        private readonly AuditableEventOccurredProducer _auditableEventOccurredProducer;
        private readonly ExternalBlobStorageSettings _externalBlobStorageSettings;

        public SubmitPayloadListener(
            ILogger<SubmitPayloadListener> logger,
            IKafkaConsumerFactory<SubmitPayloadKey, SubmitPayloadValue> kafkaConsumerFactory,
            ITransientExceptionHandler<SubmitPayloadListener, SubmitPayloadKey, SubmitPayloadValue> transientExceptionHandler,
            IDeadLetterExceptionHandler<SubmitPayloadListener, SubmitPayloadKey, SubmitPayloadValue> deadLetterExceptionHandler,
            IStorageService blobStorageService,
            ISubmissionServiceMetrics metrics,
            PayloadSubmittedProducer payloadSubmittedProducer,
            SubmissionPatientStatusPublisher patientStatus,
            AuditableEventOccurredProducer auditableEventOccurredProducer,
            IOptions<ExternalBlobStorageSettings> externalBlobStorageSettings)
            : base(logger, TopicName)
        {
            _logger = logger;

            _consumer = kafkaConsumerFactory.CreateConsumer(new()
            {
                GroupId = SubmissionConstants.ServiceName,
                EnableAutoCommit = false
            });

            _transientExceptionHandler = transientExceptionHandler;
            _transientExceptionHandler.Topic = TopicName + "-Retry";

            _deadLetterExceptionHandler = deadLetterExceptionHandler;
            _deadLetterExceptionHandler.Topic = TopicName + "-Error";

            _blobStorageService = blobStorageService;

            _metrics = metrics;

            _payloadSubmittedProducer = payloadSubmittedProducer;
            _patientStatus = patientStatus;

            _auditableEventOccurredProducer = auditableEventOccurredProducer;
            _externalBlobStorageSettings = externalBlobStorageSettings.Value;
        }

        /// <summary>
        /// Returns the consumer the listener created when it was constructed, which ConsumeAsync commits through.
        /// </summary>
        protected override IConsumer<SubmitPayloadKey, SubmitPayloadValue> CreateConsumer()
        {
            return _consumer;
        }

        /// <summary>
        /// Consumes one payload and submits it.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<SubmitPayloadKey, SubmitPayloadValue> consumer,
                                                       CancellationToken cancellationToken)
        {
            await consumer.ConsumeWithInstrumentation(ConsumeAsync, cancellationToken);
        }

        /// <summary>
        /// Sends a record that could not be consumed to the error topic and commits its offset; the base class handles
        /// anything else.
        /// </summary>
        protected override Task HandleLoopErrorAsync(IConsumer<SubmitPayloadKey, SubmitPayloadValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            }

            ConsumeResult<byte[], byte[]>? result = consumeException.ConsumerRecord;
            if (result != null)
            {
                _deadLetterExceptionHandler.HandleConsumeException(consumeException, null!);
            }

            TopicPartitionOffset? offset = result?.TopicPartitionOffset;
            if (offset == null)
            {
                consumer.SafeCommit(_logger);
            }
            else
            {
                consumer.SafeCommit([offset], _logger);
            }

            return Task.CompletedTask;
        }

        private async Task ConsumeAsync(
            ConsumeResult<SubmitPayloadKey, SubmitPayloadValue>? result,
            CancellationToken cancellationToken)
        {
            _logger.LogDebug("Consumed: {}@{}", TopicName, result?.Offset.Value);
            if (result == null)
            {
                _logger.LogWarning("Consume result is null");
                _consumer.SafeCommit(_logger);
                return;
            }
            Message<SubmitPayloadKey, SubmitPayloadValue>? message = result.Message;
            Headers? headers = message?.Headers;
            string? correlationId = headers == null ? null : KafkaHeaderHelper.GetCorrelationId(headers);
            SubmitPayloadKey? key = message?.Key;
            SubmitPayloadValue? value = message?.Value;
            
            if (key == null)
            {
                _logger.LogWarning("Message key is null");
                _consumer.SafeCommit(result, _logger);
                return;
            }
            
            if (value == null)
            {
                _logger.LogWarning("Message value is null");
                _consumer.SafeCommit(result, _logger);
                return;
            }
            
            string? facilityId = key?.FacilityId;
            var stageStopwatch = Stopwatch.StartNew();
            var patientStatusPublished = false;
            try
            {
                if (string.IsNullOrEmpty(facilityId))
                {
                    throw new DeadLetterException("Facility ID not specified.");
                }

                if (value.ReportTypes == null || value.ReportTypes.Count == 0)
                {
                    throw new DeadLetterException("Measure IDs not specified.");
                }

                // SuppressManifest skips only the external copy of manifest.ndjson. Report has already written
                // the internal manifest, patient files are still copied, and PayloadSubmitted is still produced
                // so the schedule can reach Submitted.
                if (_externalBlobStorageSettings.SuppressManifest && value.PayloadType == PayloadType.ReportSchedule)
                {
                    _logger.LogInformation(
                        "Skipping external manifest upload for ReportScheduleId={ReportScheduleId}, FacilityId={FacilityId} because ExternalBlobStorage:SuppressManifest=true.",
                        key.ReportScheduleId,
                        facilityId);

                    _payloadSubmittedProducer.Produce(
                        correlationId,
                        facilityId,
                        key.ReportScheduleId,
                        value.PayloadType,
                        value.PatientId);
                    return;
                }

                byte[]? content = null;

                if (_blobStorageService.HasInternalClient())
                {
                    try
                    {
                        content = await _blobStorageService.DownloadFromInternalAsync(value, cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to download from internal blob storage.");
                        await ProduceAuditEventAsync(facilityId, correlationId, $"Failed to download from internal blob storage: {ex}", cancellationToken);

                        throw new TransientException("Failed to download from internal blob storage.");
                    }
                }

                bool uploaded = false;
                try
                {
                    List<KeyValuePair<string, object?>> metricTags = _metrics.BuildTags(correlationId, key.ReportScheduleId, value.PatientId, facilityId, _blobStorageService.DestinationType);
                    Stopwatch uploadStopwatch = Stopwatch.StartNew();

                    await _blobStorageService.UploadToExternalAsync(key, value, content, cancellationToken);

                    uploadStopwatch.Stop();
                    _metrics.IncrementResourceCount(metricTags);
                    _metrics.IncrementUploadCount(metricTags, "success");
                    _metrics.RecordUploadDuration(uploadStopwatch.Elapsed.TotalMilliseconds, metricTags);
                    _metrics.RecordUploadSize(content.LongLength, metricTags);
                    uploaded = true;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to upload to external blob storage.");
                    await ProduceAuditEventAsync(facilityId, correlationId, $"Failed to upload to external blob storage: {ex}", cancellationToken);
                    List<KeyValuePair<string, object?>> failureTags = _metrics.BuildTags(correlationId, key.ReportScheduleId, value.PatientId, facilityId, _blobStorageService.DestinationType);
                    _metrics.IncrementUploadCount(failureTags, "failure");

                    throw new TransientException("Failed to upload to external blob storage.");
                }

                if (uploaded)
                {
                    // Status goes out before PayloadSubmitted. A failed status send retries this
                    // record, so PayloadSubmitted is not emitted without a status event.
                    // A repeated status event on that retry is acceptable.
                    if (SubmissionPatientStatus.IsPatientSubmission(value))
                    {
                        stageStopwatch.Stop();
                        try
                        {
                            _patientStatus.PublishSuccess(
                                key,
                                value,
                                correlationId,
                                stageStopwatch.ElapsedMilliseconds,
                                headers,
                                cancellationToken);
                            patientStatusPublished = true;
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            throw new TransientException("Failed to publish submission status.", ex);
                        }
                    }

                    _payloadSubmittedProducer.Produce(
                        correlationId,
                        facilityId,
                        key.ReportScheduleId,
                        value.PayloadType,
                        value.PatientId);
                }
            }
            catch (TransientException ex)
            {
                // This attempt will be retried. Do not report the patient as failed yet.
                _transientExceptionHandler.HandleException(result, ex, facilityId!);
            }
            catch (DeadLetterException ex)
            {
                if (!patientStatusPublished)
                {
                    _patientStatus.PublishTerminalFailure(key, value, headers, ex, ex.Message, cancellationToken);
                }

                _deadLetterExceptionHandler.HandleException(result, ex, facilityId!);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (!patientStatusPublished)
                {
                    _patientStatus.PublishTerminalFailure(key, value, headers, ex, ex.Message, cancellationToken);
                }

                _deadLetterExceptionHandler.HandleException(result, ex, facilityId!);
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                    _consumer.SafeCommit(result, _logger);
            }
        }

        private async Task ProduceAuditEventAsync(string facilityId, string? correlationId, string notes, CancellationToken cancellationToken = default)
        {
            AuditEventMessage auditEvent = new()
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                EventDate = DateTime.UtcNow,
                Notes = notes
            };
            try
            {
                await _auditableEventOccurredProducer.ProduceAsync(auditEvent, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to produce audit event.");
            }
        }
    }
}

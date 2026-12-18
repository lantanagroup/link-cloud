using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using SubmissionStatus = LantanaGroup.Link.Report.Domain.Enums.SubmissionStatus;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Utilities;
using System.Text;

namespace LantanaGroup.Link.Report.Listeners;

public class PayloadSubmittedListener(
    IKafkaConsumerFactory<string, PayloadSubmittedValue> kafkaConsumerFactory,
    ITransientExceptionHandler<PayloadSubmittedListener, string, PayloadSubmittedValue> transientExceptionHandler,
    IDeadLetterExceptionHandler<PayloadSubmittedListener, string, PayloadSubmittedValue> deadLetterExceptionHandler,
    ILogger<PayloadSubmittedListener> logger,
    IServiceScopeFactory serviceScopeFactory,
    ServiceInformation serviceInformation,
    IExceptionLogger<PayloadSubmittedListener> exceptionLogger)
    : KafkaListenerService<string, PayloadSubmittedValue>(logger, nameof(KafkaTopic.PayloadSubmitted))
{
    private string Name => this.GetType().Name;

    /// <summary>
    /// Redrives are published back onto this topic with the report key. A separate
    /// redrive topic would be assigned on its own and could submit the manifest twice.
    /// </summary>
    protected override IReadOnlyList<string> SubscriptionTopics => [TopicName];

    /// <summary>
    /// Sets the retry and error topics and creates the Report consumer for the PayloadSubmitted topic.
    /// </summary>
    protected override IConsumer<string, PayloadSubmittedValue> CreateConsumer()
    {
        deadLetterExceptionHandler.Topic = KafkaTopic.PayloadSubmitted.GetStringValue() + "-Error";
        transientExceptionHandler.Topic = KafkaTopic.PayloadSubmittedRetry.GetStringValue();

        var config = new ConsumerConfig()
        {
            GroupId = serviceInformation.ServiceConfigName,
            EnableAutoCommit = false
        };

        return kafkaConsumerFactory.CreateConsumer(config);
    }

    /// <summary>
    /// Consumes one message, and commits it only once it has been handled or moved to the retry or error topic.
    /// </summary>
    protected override async Task ConsumeOnceAsync(IConsumer<string, PayloadSubmittedValue> consumer,
                                                   CancellationToken cancellationToken)
    {
        await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            var accounted = false;
            try
            {
                accounted = await ProcessMessageAsync(result, consumeCancellationToken);
                if (!accounted)
                {
                    await DeadLetterCommit.RewindAsync(consumer, result, logger, consumeCancellationToken);
                }
            }
            catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
                if (accounted && result != null && !consumeCancellationToken.IsCancellationRequested)
                {
                    consumer.SafeCommit(result, logger);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
    /// </summary>
    protected override Task HandleLoopErrorAsync(IConsumer<string, PayloadSubmittedValue> consumer,
                                                 Exception exception,
                                                 CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException consumeException)
        {
            exceptionLogger.Handle(exception, "Error encountered in PayloadSubmittedListener", LogLevel.Error);
            return Task.CompletedTask;
        }

        exceptionLogger.Handle(consumeException,
                               "Error consuming message for topics",
                               LogLevel.Error,
                               null,
                               new { Topics = string.Join(", ", consumer.Subscription) });

        if (consumeException.ConsumerRecord != null)
        {
            var headers = consumeException.ConsumerRecord.Message.Headers;
            string facilityId = KafkaHeaderHelper.GetExceptionFacilityId(headers);
            deadLetterExceptionHandler.HandleConsumeException(consumeException, facilityId);
        }

        var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
        var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
        consumer.SafeCommit(offsets, logger);
        return Task.CompletedTask;
    }

    public async Task<bool> ProcessMessageAsync(ConsumeResult<string, PayloadSubmittedValue> result, CancellationToken cancellationToken)
    {
        using var metricsMode = MetricsModeScope.Begin(KafkaHeaderHelper.IsPerformanceMode(result.Message?.Headers));
        var facilityId = KafkaIdentity.Facility(result.Message.Value?.FacilityId, result.Message.Key) ?? string.Empty;
        var reportScheduleId = KafkaIdentity.ReportSchedule(result.Message.Value?.ReportScheduleId, result.Message.Key);
        if (!result.Message.Headers.TryGetLastBytes("X-Correlation-Id", out var headerValue))
        {
            throw new DeadLetterException($"{Name}: Received message without correlation ID (ReportId = {reportScheduleId}, FacilityId = {facilityId}).");
        }

        var correlationId = Encoding.UTF8.GetString(headerValue);

        using var scope = serviceScopeFactory.CreateScope();
        var reportScheduledManager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();
        var database = scope.ServiceProvider.GetRequiredService<IDatabase>();
        var reportManifestProducer = scope.ServiceProvider.GetRequiredService<ReportManifestProducer>();

        try
        {
            if (reportScheduleId is null)
            {
                throw new DeadLetterException($"{Name}: Report schedule id is missing from the message value.");
            }

            var reportTrackingId = reportScheduleId.Value;
            var patientId = KafkaIdentity.Patient(result.Message.Value?.PatientId, result.Message.Key);
            if (await PipelineAbortSkip.ShouldSkipAsync(
                    scope.ServiceProvider, logger, Name, facilityId, reportTrackingId.ToString(), cancellationToken))
                return true;

            var reportSchedule = (await reportScheduledManager.FindAsync(x => x.Id == reportTrackingId, cancellationToken)).Single();

            logger.LogDebug("Consuming PayloadSubmitted (Facility = {FacilityId}, PatientId = {PatientId}, ReportScheduleId = {ReportScheduleId})", facilityId, patientId, reportTrackingId);

            if (result.Message.Value.PayloadType == PayloadType.MeasureReportSubmissionEntry)
            {
                // Submission off: ValidationComplete already stored NotSubmitted and sent this
                // event only so the manifest check stays on the report key. Do not mark the
                // entry submitted. Nothing was copied to the external container.
                if (reportSchedule.EnableSubmission)
                {
                    var reportEntry = await database.ReportEntryRepository.FirstAsync(e => e.PatientId == patientId && e.ReportScheduleId == reportTrackingId, cancellationToken);

                    reportEntry.SubmissionStatus = SubmissionStatus.Submitted;
                    reportEntry.SubmitReportDateTime = DateTime.UtcNow;
                    reportEntry.ModifyDate = DateTime.UtcNow;
                    await database.SaveChangesAsync(cancellationToken);
                }

                await reportManifestProducer.Produce(reportSchedule, correlationId, cancellationToken);
            }
            else if (result.Message.Value.PayloadType == PayloadType.ReportSchedule)
            {
                if (reportSchedule == null)
                {
                    throw new DeadLetterException($"{Name}: Report schedule {reportTrackingId} not found");
                }

                reportSchedule.Status = ScheduleStatus.Submitted;
                reportSchedule.SubmitReportDateTime = DateTime.UtcNow;
                reportSchedule.ModifyDate = DateTime.UtcNow;
                await reportScheduledManager.UpdateAsync(reportSchedule, cancellationToken);
            }

            return true;
        }
        catch (DeadLetterException ex)
        {
            return deadLetterExceptionHandler.HandleException(result, ex, facilityId);
        }
        catch (TransientException ex)
        {
            transientExceptionHandler.HandleException(result, ex, facilityId);
            return true;
        }
        catch (TimeoutException ex)
        {
            var exceptionMessage = $"Timeout exception encountered on {DateTime.UtcNow} for topics: [PayloadSubmitted] at offset: {result.TopicPartitionOffset}";
            var transientException = new TransientException(exceptionMessage, ex);
            transientExceptionHandler.HandleException(result, transientException, facilityId);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            transientExceptionHandler.HandleException(result, ex, facilityId);
            return true;
        }
    }
}
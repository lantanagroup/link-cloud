using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Report.Listeners;

/// <summary>
/// Report's part in a retention cleanup: consumes <c>RetentionCheckRequested</c>, deletes the files Report
/// stores for each listed report, and replies with one <c>RetentionCheckComplete</c>.
/// See dev-docs/retention-report-participant.md.
/// </summary>
/// <remarks>
/// A request's offset is committed only once Kafka has its reply or its copy on <c>-Retry</c> or <c>-Error</c>,
/// or it was found to need neither. If that cannot be done, the listener goes back and reads the request again.
/// Processing a request twice is harmless, so it never checks whether a cleanup id was seen before.
/// </remarks>
public class RetentionCheckRequestedListener : KafkaListenerService<string, RetentionCheckRequestedValue>
{
    // A request covers several reports; the error handlers take a facility only for their headers.
    private const string NoFacility = "";

    /// <summary>
    /// How long Kafka lets this listener spend on one request before giving it to another instance. Report's
    /// <c>KafkaListenerHealth:MaxBusyTime</c> must be longer, or the liveness check restarts Report during a
    /// cleanup.
    /// </summary>
    public static readonly TimeSpan MaxPollInterval = TimeSpan.FromMinutes(15);

    private readonly ILogger<RetentionCheckRequestedListener> _logger;
    private readonly IKafkaConsumerFactory<string, RetentionCheckRequestedValue> _consumerFactory;
    private readonly ServiceInformation _serviceInformation;
    private readonly IOptions<ConsumerSettings> _consumerSettings;
    private readonly IDeadLetterExceptionHandler<RetentionCheckRequestedListener, string, string>
        _consumeExceptionHandler;
    private readonly IDeadLetterExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>
        _deadLetterExceptionHandler;
    private readonly ITransientExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>
        _transientExceptionHandler;
    private readonly RetentionCheckCompleteProducer _completionProducer;
    private readonly IServiceScopeFactory _serviceScopeFactory;

    /// <summary>
    /// Creates the listener and points its error handlers at the topic's <c>-Error</c> and <c>-Retry</c>
    /// companions.
    /// </summary>
    public RetentionCheckRequestedListener(
        ILogger<RetentionCheckRequestedListener> logger,
        IKafkaConsumerFactory<string, RetentionCheckRequestedValue> consumerFactory,
        ServiceInformation serviceInformation,
        IOptions<ConsumerSettings> consumerSettings,
        IDeadLetterExceptionHandler<RetentionCheckRequestedListener, string, string> consumeExceptionHandler,
        IDeadLetterExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>
            deadLetterExceptionHandler,
        ITransientExceptionHandler<RetentionCheckRequestedListener, string, RetentionCheckRequestedValue>
            transientExceptionHandler,
        RetentionCheckCompleteProducer completionProducer,
        IServiceScopeFactory serviceScopeFactory)
        : base(logger, nameof(KafkaTopic.RetentionCheckRequested))
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _consumerFactory = consumerFactory ?? throw new ArgumentNullException(nameof(consumerFactory));
        _serviceInformation = serviceInformation ?? throw new ArgumentNullException(nameof(serviceInformation));
        _consumerSettings = consumerSettings ?? throw new ArgumentNullException(nameof(consumerSettings));
        _consumeExceptionHandler = consumeExceptionHandler ??
            throw new ArgumentNullException(nameof(consumeExceptionHandler));
        _deadLetterExceptionHandler = deadLetterExceptionHandler ??
            throw new ArgumentNullException(nameof(deadLetterExceptionHandler));
        _transientExceptionHandler = transientExceptionHandler ??
            throw new ArgumentNullException(nameof(transientExceptionHandler));
        _completionProducer = completionProducer ?? throw new ArgumentNullException(nameof(completionProducer));
        _serviceScopeFactory = serviceScopeFactory ?? throw new ArgumentNullException(nameof(serviceScopeFactory));

        // An unset topic makes the handlers drop a message into a log line.
        _consumeExceptionHandler.Topic = KafkaTopic.RetentionCheckRequestedError.GetStringValue();
        _deadLetterExceptionHandler.Topic = KafkaTopic.RetentionCheckRequestedError.GetStringValue();
        _transientExceptionHandler.Topic = KafkaTopic.RetentionCheckRequestedRetry.GetStringValue();
    }

    /// <summary>
    /// How long to wait before reading a request again when its reply, or its copy for <c>-Retry</c> or
    /// <c>-Error</c>, could not be sent. Tests set it to zero.
    /// </summary>
    public TimeSpan RedeliveryDelay { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Creates the Report consumer for the RetentionCheckRequested topic.
    /// </summary>
    protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, _serviceInformation.ServiceConfigName);

    protected override IConsumer<string, RetentionCheckRequestedValue> CreateConsumer()
    {
        return _consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = _serviceInformation.ServiceConfigName,
            EnableAutoCommit = false,
            // Requests sent before Report first listened here still need an answer.
            AutoOffsetReset = AutoOffsetReset.Earliest,
            MaxPollIntervalMs = (int)MaxPollInterval.TotalMilliseconds
        });
    }

    /// <summary>
    /// Consumes one request and commits it, or goes back to it when it could not be dealt with.
    /// </summary>
    protected override async Task ConsumeOnceAsync(IConsumer<string, RetentionCheckRequestedValue> consumer,
                                                   CancellationToken cancellationToken)
    {
        await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            if (result is null)
            {
                return;
            }

            try
            {
                await HandleAsync(result, consumeCancellationToken);
            }
            catch (Exception) when (consumeCancellationToken.IsCancellationRequested)
            {
                // Left uncommitted, so the request is read again after the restart.
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Retention cleanup {RetentionCleanupId} could not be answered, or sent to the retry or error " +
                    "topic; reading the request again in {Delay}.",
                    result.Message.Value?.RetentionCleanupId.SanitizeForLog(),
                    RedeliveryDelay);

                await GoBackAsync(consumer, result.TopicPartitionOffset, consumeCancellationToken);
                return;
            }

            consumer.SafeCommit(result, _logger);
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be deserialized to the error topic and commits past it. It gets no
    /// reply, because its cleanup id cannot be read. Goes back to the record when the error topic cannot take it.
    /// </summary>
    protected override async Task HandleLoopErrorAsync(IConsumer<string, RetentionCheckRequestedValue> consumer,
                                                       Exception exception,
                                                       CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException { ConsumerRecord: { Message: not null } record } consumeException)
        {
            await base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            return;
        }

        try
        {
            await _consumeExceptionHandler.HandleConsumeExceptionAsync(consumeException, NoFacility, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Thrown from here, it would stop the whole service.
            _logger.LogError(
                ex,
                "The unreadable retention request at {Offset} could not be sent to the error topic; reading it again " +
                "in {Delay}.",
                record.TopicPartitionOffset,
                RedeliveryDelay);

            await GoBackAsync(consumer, record.TopicPartitionOffset, cancellationToken);
            return;
        }

        consumer.SafeCommit([new TopicPartitionOffset(record.TopicPartition, record.Offset + 1)], _logger);
    }

    // Consuming on instead would let the next commit pass this record, and it would be lost.
    private async Task GoBackAsync(IConsumer<string, RetentionCheckRequestedValue> consumer,
                                   TopicPartitionOffset offset,
                                   CancellationToken cancellationToken)
    {
        consumer.Seek(offset);
        await Task.Delay(RedeliveryDelay, cancellationToken);
    }

    private async Task HandleAsync(ConsumeResult<string, RetentionCheckRequestedValue> result,
                                   CancellationToken cancellationToken)
    {
        result.Message.Headers ??= [];
        var request = result.Message.Value;

        if (request is not null && !IsAddressedToReport(request))
        {
            _logger.LogInformation(
                "Ignored retention cleanup {RetentionCleanupId}: its participants do not include {ServiceName}.",
                request.RetentionCleanupId.SanitizeForLog(),
                ReportConstants.RetentionParticipantServiceName);
            return;
        }

        // None of these can succeed on a retry, and without a cleanup id and reports there is nothing to reply.
        if (request?.Reports is null ||
            request.Reports.Count == 0 ||
            !Guid.TryParse(request.RetentionCleanupId, out _) ||
            !Enum.IsDefined(request.Mode))
        {
            await _deadLetterExceptionHandler.HandleExceptionAsync(
                result,
                new DeadLetterException("Invalid RetentionCheckRequested message: it needs a RetentionCleanupId " +
                                        "that is a UUID, a Mode of Scrub or Purge, and at least one report."),
                NoFacility,
                cancellationToken);
            return;
        }

        var cleanupId = request.RetentionCleanupId;
        var reports = ReportsToAnswer(request);
        var results = new List<RetentionReportResult>();

        _logger.LogInformation("Retention cleanup {RetentionCleanupId} started: {Count} reports, mode {Mode}.",
                               cleanupId.SanitizeForLog(),
                               reports.Count,
                               request.Mode);

        try
        {
            foreach (var (reportScheduleId, report) in reports)
            {
                await ScrubReportAsync(request, reportScheduleId, report, results, cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            await HandleRequestFailureAsync(result, reports.Values, results, ex, cancellationToken);
            return;
        }

        await _completionProducer.SendAsync(cleanupId, results, cancellationToken);

        _logger.LogInformation(
            "Retention cleanup {RetentionCleanupId} finished: {Failed} of {Count} reports failed, {Deleted} files " +
            "deleted.",
            cleanupId.SanitizeForLog(),
            results.Count(r => r.Status == RetentionResultStatus.Failed),
            results.Count,
            results.Sum(r => r.RecordsAffected));
    }

    /// <summary>
    /// Deletes one report's files and records the outcome in <paramref name="results"/>. Throws only for a
    /// shutdown or a failure that every report would hit, and records what it had deleted by then.
    /// </summary>
    private async Task ScrubReportAsync(RetentionCheckRequestedValue request,
                                        Guid reportScheduleId,
                                        RetentionReport report,
                                        List<RetentionReportResult> results,
                                        CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _serviceScopeFactory.CreateAsyncScope();
            var scrubber = scope.ServiceProvider.GetRequiredService<IReportRetentionScrubber>();

            var deleted = await scrubber.ScrubAsync(report.FacilityId,
                                                    reportScheduleId,
                                                    request.Mode,
                                                    cancellationToken);

            results.Add(_completionProducer.Completed(report.ReportScheduleId, deleted));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The full exception stays here. The reply carries only its type.
            _logger.LogError(
                ex,
                "Retention cleanup {RetentionCleanupId} failed for report {ReportScheduleId}, facility {FacilityId}.",
                request.RetentionCleanupId.SanitizeForLog(),
                reportScheduleId,
                report.FacilityId.SanitizeForLog());

            results.Add(_completionProducer.Failed(report.ReportScheduleId,
                                                   (ex as ReportScrubException)?.RecordsDeleted ?? 0,
                                                   RetentionCheckCompleteProducer.ErrorMessage(ex)));

            if (RetentionParticipantRules.IsRequestWide(ex))
            {
                throw;
            }
        }
    }

    /// <summary>
    /// Sends the request to <c>-Retry</c>. After the last attempt it replies that every report failed and
    /// then sends the request to <c>-Error</c>, in that order, so a request there has always been answered.
    /// </summary>
    private async Task HandleRequestFailureAsync(ConsumeResult<string, RetentionCheckRequestedValue> result,
                                                 IEnumerable<RetentionReport> reports,
                                                 List<RetentionReportResult> results,
                                                 Exception failure,
                                                 CancellationToken cancellationToken)
    {
        var request = result.Message.Value;
        var errorMessage = RetentionCheckCompleteProducer.ErrorMessage(failure);

        AddressToReport(result.Message);

        if (!RetentionParticipantRules.IsLastAttempt(result.Message.Headers, _consumerSettings.Value))
        {
            // A new exception with the safe message: the handler copies the message and stack trace to headers.
            await _transientExceptionHandler.HandleExceptionAsync(result,
                                                                  new TransientException(errorMessage),
                                                                  NoFacility,
                                                                  cancellationToken);
            return;
        }

        // What this attempt deleted is gone even though the request failed, so the reply still counts it.
        var deleted = results.ToDictionary(r => r.ReportScheduleId!, r => r.RecordsAffected);
        var failed = reports
            .Select(r => _completionProducer.Failed(r.ReportScheduleId,
                                                    deleted.GetValueOrDefault(r.ReportScheduleId),
                                                    errorMessage))
            .ToList();

        await _completionProducer.SendAsync(request.RetentionCleanupId, failed, cancellationToken);

        _logger.LogError(
            "Retention cleanup {RetentionCleanupId} ran out of retries: replied that all {Count} reports failed, " +
            "and sending the request to the error topic.",
            request.RetentionCleanupId.SanitizeForLog(),
            failed.Count);

        await _deadLetterExceptionHandler.HandleExceptionAsync(result,
                                                               new DeadLetterException(errorMessage),
                                                               NoFacility,
                                                               cancellationToken);
    }

    /// <summary>
    /// The reports to process, each once. Report matches a result by its report id, so one without a usable
    /// id cannot be answered.
    /// </summary>
    private Dictionary<Guid, RetentionReport> ReportsToAnswer(RetentionCheckRequestedValue request)
    {
        var reports = new Dictionary<Guid, RetentionReport>();

        foreach (var report in request.Reports)
        {
            if (!Guid.TryParse(report?.ReportScheduleId, out var reportScheduleId))
            {
                _logger.LogWarning(
                    "Retention cleanup {RetentionCleanupId} lists a report whose id is missing or not a UUID; " +
                    "skipping it.",
                    request.RetentionCleanupId.SanitizeForLog());
                continue;
            }

            reports.TryAdd(reportScheduleId, report);
        }

        return reports;
    }

    // An empty or missing list means every participant.
    private static bool IsAddressedToReport(RetentionCheckRequestedValue request)
    {
        return request.Participants is null ||
               request.Participants.Count == 0 ||
               request.Participants.Contains(ReportConstants.RetentionParticipantServiceName,
                                             StringComparer.OrdinalIgnoreCase);
    }

    // Every participant reads the request topic, and .NET retries are sent back to it. Naming only Report keeps
    // this retry from making the others clean up again. Dropping an earlier service's header lets the error
    // handler stamp Report's; RetryListener discards a retry stamped by another service.
    private static void AddressToReport(Message<string, RetentionCheckRequestedValue> message)
    {
        message.Value.Participants = [ReportConstants.RetentionParticipantServiceName];
        message.Headers.Remove(KafkaConstants.HeaderConstants.ExceptionService);
    }
}

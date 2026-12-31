using System.Diagnostics;
using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.MeasureEvalFirely.Configuration;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.MeasureEvalFirely.Services;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.MeasureEvalFirely.Listeners;

/// <summary>
/// Reads one fixed partition of ResourcesNormalized and evaluates one patient at a time.
/// See dev-docs/measureeval-side-by-side.md.
/// </summary>
public class ResourcesNormalizedListener : KafkaListenerService<string, ResourcesNormalizedValue>
{
    /// <summary>
    /// No other consumer may use this group. Kafka refuses commits from a consumer with a fixed partition while its
    /// group has members that subscribe.
    /// </summary>
    public const string ConsumerGroup = "measureeval-firely";

    // Not the -Retry topic: MeasureEval reads that one and would evaluate the message.
    private const string ErrorTopic = $"{nameof(KafkaTopic.ResourcesNormalized)}-Error";

    private readonly ILogger<ResourcesNormalizedListener> _logger;
    private readonly IKafkaConsumerFactory<string, ResourcesNormalizedValue> _consumerFactory;
    private readonly IDeadLetterExceptionHandler<ResourcesNormalizedListener, string, ResourcesNormalizedValue> _deadLetters;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly MeasureEvalFirelySettings _settings;

    public ResourcesNormalizedListener(
        ILogger<ResourcesNormalizedListener> logger,
        IKafkaConsumerFactory<string, ResourcesNormalizedValue> consumerFactory,
        IDeadLetterExceptionHandler<ResourcesNormalizedListener, string, ResourcesNormalizedValue> deadLetters,
        IServiceScopeFactory scopeFactory,
        IOptions<MeasureEvalFirelySettings> settings)
        : base(logger, nameof(KafkaTopic.ResourcesNormalized))
    {
        _logger = logger;
        _consumerFactory = consumerFactory;
        _deadLetters = deadLetters;
        _deadLetters.Topic = ErrorTopic;
        _scopeFactory = scopeFactory;
        _settings = settings.Value;
    }

    protected override IConsumer<string, ResourcesNormalizedValue> CreateConsumer()
    {
        return _consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = ConsumerGroup,
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest
        });
    }

    protected override void StartConsuming(IConsumer<string, ResourcesNormalizedValue> consumer)
    {
        consumer.Assign(new TopicPartition(TopicName, _settings.Partition));
    }

    protected override Task ConsumeOnceAsync(
        IConsumer<string, ResourcesNormalizedValue> consumer,
        CancellationToken cancellationToken)
    {
        return consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            await HandleAsync(result!, consumeCancellationToken);
            consumer.Commit(result);
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that is not valid JSON to the error topic and commits past it.
    /// </summary>
    protected override async Task HandleLoopErrorAsync(
        IConsumer<string, ResourcesNormalizedValue> consumer,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException
            {
                Error.Code: ErrorCode.Local_KeyDeserialization or ErrorCode.Local_ValueDeserialization
            } unreadable)
        {
            await base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
            return;
        }

        await _deadLetters.HandleConsumeExceptionAsync(unreadable, string.Empty, cancellationToken);
        consumer.SafeCommitPastUnreadable(unreadable, _logger);
    }

    /// <summary>
    /// Evaluates a message, trying again after a failure that may pass. When it returns, the message is either
    /// evaluated or on the error topic; it throws if neither could be done, which stops the service without a commit.
    /// </summary>
    internal async Task HandleAsync(ConsumeResult<string, ResourcesNormalizedValue> result, CancellationToken cancellationToken)
    {
        for (var attempt = 1;; attempt++)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                var request = EvaluationRequest.Create(result.Message.Key, result.Message.Value);

                // A new scope, so that a repeated try does not see entities that the failed one changed.
                await using var scope = _scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<PatientEvaluationService>()
                           .EvaluateAsync(request, result.Message.Headers, cancellationToken);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is not DeadLetterException && attempt < _settings.MaxAttempts)
            {
                _logger.LogWarning(ex,
                                   "Evaluation of {Offset} failed on try {Attempt} of {MaxAttempts}.",
                                   result.TopicPartitionOffset,
                                   attempt,
                                   _settings.MaxAttempts);
                await Task.Delay(_settings.RetryDelay, cancellationToken);
            }
            catch (Exception ex)
            {
                await FailAsync(result, ex, Stopwatch.GetElapsedTime(started), cancellationToken);
                return;
            }
        }
    }

    private async Task FailAsync(
        ConsumeResult<string, ResourcesNormalizedValue> result,
        Exception failure,
        TimeSpan elapsed,
        CancellationToken cancellationToken)
    {
        var (facilityId, value) = (result.Message.Key, result.Message.Value);
        await using var scope = _scopeFactory.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<PatientEvaluationService>();
        await service.FailAsync(facilityId, value, failure, elapsed, result.Message.Headers, cancellationToken);

        var deadLetter = failure as DeadLetterException ?? new DeadLetterException(failure.Message, failure);
        await _deadLetters.HandleExceptionAsync(result, deadLetter, facilityId ?? string.Empty, cancellationToken);

        if (!string.IsNullOrWhiteSpace(value?.CacheKey))
        {
            _logger.LogInformation("Removing the cached resources of failed correlation {CorrelationId}.",
                                   value.CacheKey.SanitizeForLog());
            await service.DeleteCachedResourcesAsync(value.CacheKey, cancellationToken);
        }
    }
}

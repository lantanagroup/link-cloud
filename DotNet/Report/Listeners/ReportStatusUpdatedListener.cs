using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Utilities;

namespace LantanaGroup.Link.Report.Listeners;

public sealed class ReportStatusUpdatedListener(
    IKafkaConsumerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue> consumerFactory,
    IDeadLetterExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue> deadLetterHandler,
    ITransientExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue> retryHandler,
    ServiceInformation serviceInformation,
    IServiceScopeFactory serviceScopeFactory,
    ILogger<ReportStatusUpdatedListener> logger)
    : KafkaListenerService<ReportStatusUpdatedKey, ReportStatusUpdatedValue>(logger, nameof(KafkaTopic.ReportStatusUpdated))
{
    // The status event contract does not carry a facility ID.
    private const string NoFacility = "";
    private readonly ILogger<ReportStatusUpdatedListener> _logger = logger;

    protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, serviceInformation.ServiceConfigName);

    protected override IConsumer<ReportStatusUpdatedKey, ReportStatusUpdatedValue> CreateConsumer()
    {
        deadLetterHandler.Topic = KafkaTopic.ReportStatusUpdatedError.GetStringValue();
        retryHandler.Topic = KafkaTopic.ReportStatusUpdatedRetry.GetStringValue();

        return consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = serviceInformation.ServiceConfigName,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        });
    }

    protected override Task ConsumeOnceAsync(
        IConsumer<ReportStatusUpdatedKey, ReportStatusUpdatedValue> consumer,
        CancellationToken cancellationToken)
    {
        return consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            var accounted = false;
            try
            {
                await ProcessMessageAsync(result, consumeCancellationToken);
                accounted = true;
            }
            catch (DeadLetterException ex)
            {
                accounted = await DeadLetterCommit.AccountAsync(
                    deadLetterHandler.HandleException(result, ex, NoFacility),
                    consumer, result, _logger, consumeCancellationToken);
            }
            catch (Exception ex) when (!consumeCancellationToken.IsCancellationRequested)
            {
                retryHandler.HandleException(result, ex, NoFacility);
                accounted = true;
            }

            consumeCancellationToken.ThrowIfCancellationRequested();
            if (accounted)
            {
                consumer.SafeCommit(result, _logger);
            }
        }, cancellationToken);
    }

    protected override Task HandleLoopErrorAsync(
        IConsumer<ReportStatusUpdatedKey, ReportStatusUpdatedValue> consumer,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException consumeException)
        {
            return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
        }

        if (consumeException.ConsumerRecord is { } record)
        {
            deadLetterHandler.HandleConsumeException(consumeException, NoFacility);
            consumer.SafeCommit([new TopicPartitionOffset(record.TopicPartition, record.Offset + 1)], _logger);
            return Task.CompletedTask;
        }

        _logger.LogDebug(consumeException, "Could not consume from {Topic}", TopicName);
        return Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
    }

    public async Task ProcessMessageAsync(ConsumeResult<ReportStatusUpdatedKey, ReportStatusUpdatedValue> result, CancellationToken cancellationToken)
    {
        using var scope = serviceScopeFactory.CreateScope();
        var reportStatusManager = scope.ServiceProvider.GetRequiredService<IReportStatusManager>();
        await reportStatusManager.UpdateReportEntryStatusAsync(result.Message.Value, cancellationToken);
    }
}

using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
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
    ILogger<ReportStatusUpdatedListener> logger) : BackgroundService
{
    // The status event contract does not carry a facility ID.
    private const string NoFacility = "";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        deadLetterHandler.Topic = KafkaTopic.ReportStatusUpdatedError.GetStringValue();
        retryHandler.Topic = KafkaTopic.ReportStatusUpdatedRetry.GetStringValue();

        using var consumer = consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = serviceInformation.ServiceConfigName,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false
        });

        consumer.Subscribe(nameof(KafkaTopic.ReportStatusUpdated));
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await consumer.ConsumeWithInstrumentation(async (result, cancellationToken) =>
                    {
                        try
                        {
                            await ProcessMessageAsync(result, cancellationToken);
                        }
                        catch (DeadLetterException ex)
                        {
                            deadLetterHandler.HandleException(result, ex, NoFacility);
                        }
                        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                        {
                            retryHandler.HandleException(result, ex, NoFacility);
                        }

                        cancellationToken.ThrowIfCancellationRequested();
                        consumer.SafeCommit(result, logger);
                    }, stoppingToken);
                }
                catch (ConsumeException ex) when (!ex.Error.IsFatal && ex.ConsumerRecord is { } record)
                {
                    deadLetterHandler.HandleConsumeException(ex, NoFacility);
                    consumer.SafeCommit([new TopicPartitionOffset(record.TopicPartition, record.Offset + 1)], logger);
                }
                catch (ConsumeException ex) when (!ex.Error.IsFatal)
                {
                    logger.LogDebug(ex, "Could not consume from {Topic}", nameof(KafkaTopic.ReportStatusUpdated));
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            consumer.Close();
        }
    }

    public async Task ProcessMessageAsync(ConsumeResult<ReportStatusUpdatedKey, ReportStatusUpdatedValue> result, CancellationToken cancellationToken)
    {
        using var scope = serviceScopeFactory.CreateScope();
        var reportStatusManager = scope.ServiceProvider.GetRequiredService<IReportStatusManager>();
        await reportStatusManager.UpdateReportEntryStatusAsync(result.Message.Value, cancellationToken);
    }
}

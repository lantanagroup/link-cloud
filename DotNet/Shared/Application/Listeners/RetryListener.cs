using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Error;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quartz;
using System.Text;
using System.Xml;

namespace LantanaGroup.Link.Shared.Application.Listeners
{
    public class RetryListener : BackgroundService
    {
        private readonly ILogger<RetryListener> _logger;

        private readonly IKafkaConsumerFactory<string, string> _kafkaConsumerFactory;

        private readonly ISchedulerFactory _schedulerFactory;
        private readonly IOptions<ConsumerSettings> _consumerSettings;
        private readonly IRetryModelFactory _retryEntityFactory;
        private readonly IDeadLetterExceptionHandler<RetryListener, string, string> _deadLetterExceptionHandler;
        private readonly RetryListenerSettings _retryListenerSettings;
        private readonly ServiceInformation _serviceInformation;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly object _resumeLock = new();
        private Timer? _resumeTimer;
        private IConsumer<string, string>? _pausedConsumer;
        private List<TopicPartition> _pausedPartitions = [];

        public RetryListener(ILogger<RetryListener> logger,
            IKafkaConsumerFactory<string, string> kafkaConsumerFactory,
            ISchedulerFactory schedulerFactory,
            IOptions<ConsumerSettings> consumerSettings,
            IRetryModelFactory retryEntityFactory,
            IDeadLetterExceptionHandler<RetryListener, string, string> deadLetterExceptionHandler,
            RetryListenerSettings retryListenerSettings,
            ServiceInformation serviceInformation,
            IServiceScopeFactory serviceScopeFactory)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _schedulerFactory = schedulerFactory ?? throw new ArgumentException(nameof(schedulerFactory));
            _consumerSettings = consumerSettings ?? throw new ArgumentException(nameof(consumerSettings));
            _retryEntityFactory = retryEntityFactory ?? throw new ArgumentException(nameof(retryEntityFactory));
            _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentException(nameof(deadLetterExceptionHandler));
            _serviceScopeFactory = serviceScopeFactory ?? throw new ArgumentException(nameof(serviceScopeFactory));
            _retryListenerSettings = retryListenerSettings ?? throw new ArgumentException(nameof(retryListenerSettings));
            _serviceInformation = serviceInformation ?? throw new ArgumentException(nameof(serviceInformation));
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            return Task.Run(() => StartConsumerLoop(stoppingToken), stoppingToken);
        }

        private async Task StartConsumerLoop(CancellationToken cancellationToken)
        {
            var serviceName = string.IsNullOrWhiteSpace(_serviceInformation.ServiceConfigName)
                ? _serviceInformation.ServiceName
                : _serviceInformation.ServiceConfigName;
            var config = new ConsumerConfig()
            {
                GroupId = serviceName + "-retry",
                EnableAutoCommit = false
            };

            using var consumer = _kafkaConsumerFactory.CreateConsumer(config);

            try
            {
                var topics = _retryListenerSettings.Topics
                    .Select(topic => ToServiceRetryTopic(topic, serviceName))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                consumer.Subscribe(topics);

                _logger.LogInformation("Started {ServiceName} retry consumer for topics: [{Topics}] {Timestamp}", _serviceInformation.ServiceConfigName, string.Join(", ", consumer.Subscription), DateTime.UtcNow);

                while (!cancellationToken.IsCancellationRequested)
                {
                    ConsumeResult<string, string>? consumeResult;

                    try
                    {
                        await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
                        {
                            consumeResult = result;
                            var accounted = false;

                            try
                            {
                                if (consumeResult.Message.Headers.TryGetLastBytes(KafkaConstants.HeaderConstants.ExceptionService, out var exceptionService))
                                {
                                    //If retry event is not from the exception service, disregard the retry event
                                    if (Encoding.UTF8.GetString(exceptionService) != _serviceInformation.ServiceConfigName)
                                    {
                                        _logger.LogWarning("Service that Retry instance is running in ({instanceServiceName}) is different from the service that produced the message ({messageServiceName}). Message will be disregarded.", _serviceInformation.ServiceConfigName, Encoding.UTF8.GetString(exceptionService));
                                        accounted = true;
                                        return;
                                    }
                                }

                                if (consumeResult.Message.Headers.TryGetLastBytes(KafkaConstants.HeaderConstants.RetryCount, out var retryCount))
                                {
                                    int countValue = int.Parse(Encoding.UTF8.GetString(retryCount));

                                    //Dead letter if the retry count exceeds the configured retry duration count
                                    if (countValue > _consumerSettings.Value.ConsumerRetryDuration.Count())
                                    {
                                        throw new DeadLetterException($"Retry count exceeded for message with key: {consumeResult.Message.Key}");
                                    }
                                }

                                using var scope = _serviceScopeFactory.CreateScope();

                                var retryModel = _retryEntityFactory.CreateRetryModel(consumeResult, _consumerSettings.Value);

                                var scheduler = await _schedulerFactory.GetScheduler(consumeCancellationToken);

                                await RetryScheduleService.CreateJobAndTrigger(retryModel, scheduler, consumeCancellationToken);
                                _logger.LogInformation("Scheduling retry for {Topic}-{Id} at {ScheduledTrigger}, Retry Count: {RetryCount}", retryModel.Topic, retryModel.Id, retryModel.ScheduledTrigger, retryModel.RetryCount);
                                accounted = true;
                            }
                            catch (DeadLetterException ex)
                            {
                                var facilityId = GetStringValueFromHeader(consumeResult.Message.Headers, KafkaConstants.HeaderConstants.ExceptionFacilityId);
                                var mainTopic = KafkaTopicNames.TryMainFromRetry(consumeResult.Topic, out var parsed, out _)
                                    ? parsed
                                    : consumeResult.Topic;
                                _deadLetterExceptionHandler.Topic = KafkaTopicNames.Error(mainTopic);
                                accounted = await DeadLetterCommit.AccountAsync(
                                    _deadLetterExceptionHandler.HandleException(consumeResult, ex, facilityId),
                                    consumer,
                                    consumeResult,
                                    _logger,
                                    consumeCancellationToken);
                            }
                            catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception ex) when (DatabaseTransientFailure.IsTransient(ex))
                            {
                                // Scheduling never started, so this attempt does not count. Leave the
                                // offset uncommitted and pause. Seek stays on this thread; one timer
                                // resumes the assignment after the first configured duration.
                                accounted = false;
                                if (consumeResult != null)
                                {
                                    DeferForDatabaseOutage(consumer, consumeResult, ex);
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogError(ex, "Error in {ServiceName} retry consumer for topics: [{Topics}] at {Timestamp}", _serviceInformation.ServiceConfigName, string.Join(", ", consumer.Subscription), DateTime.UtcNow);
                                accounted = true;
                            }
                            finally
                            {
                                if (accounted && consumeResult != null && !consumeCancellationToken.IsCancellationRequested)
                                {
                                    consumer.SafeCommit(consumeResult, _logger);
                                }
                            }

                        }, cancellationToken);
                    }
                    catch (ConsumeException ex)
                    {
                        var facilityId = GetStringValueFromHeader(ex.ConsumerRecord.Message.Headers, KafkaConstants.HeaderConstants.ExceptionFacilityId);

                        var failedTopic = ex.ConsumerRecord.Topic ?? string.Empty;
                        var mainTopic = KafkaTopicNames.TryMainFromRetry(failedTopic, out var parsed, out _)
                            ? parsed
                            : failedTopic;
                        _deadLetterExceptionHandler.Topic = KafkaTopicNames.Error(mainTopic);
                        _deadLetterExceptionHandler.HandleConsumeException(ex, facilityId);
                        _logger.LogError(ex, "Error consuming message for topics: [{Topics}] at {Timestamp}", string.Join(", ", consumer.Subscription), DateTime.UtcNow);
                        continue;
                    }
                }
            }
            catch (OperationCanceledException oce)
            {
                _logger.LogError(oce, "Operation Cancelled: {Message}", oce.Message);
                consumer.Close();
                consumer.Dispose();
            }
            finally
            {
                DisposeResumeTimer();
            }

        }

        /// <summary>
        /// Puts the failed record back and pauses this consumer until the first configured retry duration elapses.
        /// </summary>
        private void DeferForDatabaseOutage(IConsumer<string, string> consumer, ConsumeResult<string, string> result, Exception failure)
        {
            var delay = FirstConfiguredDelay();
            consumer.Seek(result.TopicPartitionOffset);

            var paused = consumer.Assignment?.ToList() ?? [];
            var consumed = result.TopicPartition;
            if (!paused.Any(partition => partition.Topic == consumed.Topic && partition.Partition == consumed.Partition))
            {
                paused.Add(consumed);
            }

            try
            {
                consumer.Pause(paused);
            }
            catch (KafkaException ex)
            {
                _logger.LogWarning(ex, "Retry consumer could not pause assigned partitions during a database outage.");
            }

            lock (_resumeLock)
            {
                _pausedConsumer = consumer;
                _pausedPartitions = paused;
                _resumeTimer ??= new Timer(_ => ResumeAfterDatabaseOutage(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _resumeTimer.Change(delay, Timeout.InfiniteTimeSpan);
            }

            _logger.LogWarning(
                failure,
                "Database unavailable while scheduling a retry for {Topic} at offset {Offset}. The message stays uncommitted and consumption pauses for {Delay}.",
                result.Topic,
                result.Offset.Value,
                delay);
        }

        /// <summary>
        /// Resumes the partitions paused for a database outage. Runs on the timer thread.
        /// </summary>
        private void ResumeAfterDatabaseOutage()
        {
            lock (_resumeLock)
            {
                if (_pausedConsumer == null || _pausedPartitions.Count == 0)
                {
                    return;
                }

                try
                {
                    _pausedConsumer.Resume(_pausedPartitions);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Retry consumer resume after a database outage did not complete.");
                }
            }
        }

        private TimeSpan FirstConfiguredDelay()
        {
            var durations = _consumerSettings.Value?.ConsumerRetryDuration;
            if (durations == null || durations.Count == 0)
            {
                return TimeSpan.FromSeconds(20);
            }

            try
            {
                var parsed = XmlConvert.ToTimeSpan(durations[0]);
                return parsed > TimeSpan.Zero ? parsed : TimeSpan.FromSeconds(20);
            }
            catch (FormatException)
            {
                return TimeSpan.FromSeconds(20);
            }
        }

        private void DisposeResumeTimer()
        {
            lock (_resumeLock)
            {
                _resumeTimer?.Dispose();
                _resumeTimer = null;
                _pausedConsumer = null;
                _pausedPartitions = [];
            }
        }

        private static string ToServiceRetryTopic(string topic, string serviceName)
        {
            if (KafkaTopicNames.TryMainFromRetry(topic, out _, out _))
            {
                return topic;
            }

            const string sharedSuffix = "-Retry";
            var main = topic.EndsWith(sharedSuffix, StringComparison.Ordinal)
                ? topic[..^sharedSuffix.Length]
                : topic;
            return KafkaTopicNames.Retry(main, serviceName);
        }

        private static string GetStringValueFromHeader(Headers headers, string key)
        {
            string returnVal = string.Empty;

            if (headers.TryGetLastBytes(key, out var facilityIdBytes))
            {
                returnVal = Encoding.UTF8.GetString(facilityIdBytes);
            }

            return returnVal;
        }
    }
}

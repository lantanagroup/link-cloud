using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using Quartz;
using System.Text;

namespace LantanaGroup.Link.Report.Listeners
{
    public class ReportScheduledListener : KafkaListenerService<string, ReportScheduledValue>
    {
        private readonly ILogger<ReportScheduledListener> _logger;
        private readonly IKafkaConsumerFactory<string, ReportScheduledValue> _kafkaConsumerFactory;
        private readonly ITransientExceptionHandler<ReportScheduledListener, string, ReportScheduledValue> _transientExceptionHandler;
        private readonly IDeadLetterExceptionHandler<ReportScheduledListener, string, ReportScheduledValue> _deadLetterExceptionHandler;
        private readonly IQuartzJobHelper _quartzJobHelper;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ServiceInformation _serviceInformation;
        private readonly BlobStorageService _blobStorageService;

        private readonly IExceptionLogger<ReportScheduledListener> _exceptionLogger;

        public ReportScheduledListener(ILogger<ReportScheduledListener> logger,
            IKafkaConsumerFactory<string, ReportScheduledValue> kafkaConsumerFactory,
            IQuartzJobHelper quartzJobHelper,
            ITransientExceptionHandler<ReportScheduledListener, string, ReportScheduledValue> transientExceptionHandler,
            IDeadLetterExceptionHandler<ReportScheduledListener, string, ReportScheduledValue> deadLetterExceptionHandler,
            IServiceScopeFactory serviceScopeFactory,
            BlobStorageService blobStorageService,
            ServiceInformation serviceInformation,
            IExceptionLogger<ReportScheduledListener> exceptionLogger)
            : base(logger, nameof(KafkaTopic.ReportScheduled))
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentException(nameof(kafkaConsumerFactory));
            _quartzJobHelper = quartzJobHelper;
            _serviceScopeFactory = serviceScopeFactory;
            _serviceInformation = serviceInformation;

            _transientExceptionHandler = transientExceptionHandler ?? throw new ArgumentException(nameof(transientExceptionHandler));
            _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentException(nameof(deadLetterExceptionHandler));

            _transientExceptionHandler.Topic = nameof(KafkaTopic.ReportScheduled) + "-Retry";
            _deadLetterExceptionHandler.Topic = nameof(KafkaTopic.ReportScheduled) + "-Error";

            _blobStorageService = blobStorageService;
            _exceptionLogger = exceptionLogger ?? throw new ArgumentNullException(nameof(exceptionLogger));
        }

        /// <summary>
        /// Creates the Report consumer for the ReportScheduled topic.
        /// </summary>
        protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, _serviceInformation.ServiceConfigName);

        protected override IConsumer<string, ReportScheduledValue> CreateConsumer()
        {
            var config = new ConsumerConfig()
            {
                GroupId = _serviceInformation.ServiceConfigName,
                EnableAutoCommit = false
            };

            return _kafkaConsumerFactory.CreateConsumer(config);
        }

        /// <summary>
        /// Consumes one message and hands it to the listener's message handling.
        /// </summary>
        protected override async Task ConsumeOnceAsync(IConsumer<string, ReportScheduledValue> consumer,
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
        protected override Task HandleLoopErrorAsync(IConsumer<string, ReportScheduledValue> consumer,
                                                     Exception exception,
                                                     CancellationToken cancellationToken)
        {
            if (exception is not ConsumeException consumeException)
            {
                _exceptionLogger.Handle(exception, "Error encountered in ReportScheduledListener", LogLevel.Error);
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

        public async Task<bool> ProcessMessageAsync(ConsumeResult<string, ReportScheduledValue> result, CancellationToken cancellationToken)
        {
            string facilityId = string.Empty;
            try
            {
                if (result == null)
                {
                    throw new DeadLetterException("ReportScheduled event is null.");
                }

                using var metricsMode = MetricsModeScope.Begin(KafkaHeaderHelper.IsPerformanceMode(result.Message?.Headers));
                var value = result.Message.Value;

                if (!value.IsValid())
                {
                    throw new DeadLetterException("Invalid Report Scheduled event");
                }

                using var scope = _serviceScopeFactory.CreateScope();
                var reportScheduleManager = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

                facilityId = KafkaIdentity.Facility(value?.FacilityId, result.Message.Key) ?? string.Empty;
                var startDate = value.StartDate;
                var endDate = value.EndDate;
                var frequency = value.Frequency;
                var reportId = value.ReportTrackingId!.Value;

                if (await PipelineAbortSkip.ShouldSkipAsync(
                        scope.ServiceProvider, _logger, nameof(ReportScheduledListener), facilityId, reportId.ToString(), cancellationToken))
                    return true;

                var reportTypes = value.ReportTypes;

                var reportSchedule = await reportScheduleManager.SingleOrDefaultAsync(x => x.Id == reportId, cancellationToken);
                if (reportSchedule != null)
                {
                    if (reportSchedule.FacilityId != facilityId || reportSchedule.ReportStartDate != startDate ||
                        reportSchedule.ReportEndDate != endDate || reportSchedule.Frequency != frequency ||
                        reportSchedule.AdHocType.HasValue ||
                        !reportSchedule.ReportTypes.ToHashSet(StringComparer.Ordinal).SetEquals(reportTypes))
                    {
                        throw new DeadLetterException($"Report with id {reportId} already exists with different scheduling details.");
                    }

                    if (reportSchedule.EndOfReportPeriodJobHasRun || reportSchedule.IsDeleted == true)
                        return true;
                }
                else
                {
                    reportSchedule = new ReportScheduleModel
                    {
                        Id = reportId,
                        FacilityId = facilityId,
                        ReportStartDate = startDate,
                        ReportEndDate = endDate,
                        Frequency = frequency,
                        ReportTypes = reportTypes,
                        Status = ScheduleStatus.Scheduled,
                        CreateDate = DateTime.UtcNow
                    };

                    var nhsnOrgId = await NhsnOrgIdLookup.ResolveAsync(
                        scope.ServiceProvider.GetRequiredService<ITenantApiService>(),
                        facilityId,
                        _logger,
                        cancellationToken);
                    reportSchedule.NhsnOrgId = nhsnOrgId;
                    var reportName = _blobStorageService.CreateReportName(reportSchedule, nhsnOrgId);
                    reportSchedule.PayloadRootUri = _blobStorageService.GetUri(reportName)?.ToString();
                    reportSchedule = await reportScheduleManager.AddAsync(reportSchedule, cancellationToken);
                }

                try
                {
                    await _quartzJobHelper.ScheduleJob<EndOfReportPeriodJob>(new Dictionary<string, object>
                    {
                        { "ReportScheduleId", reportSchedule.Id },
                        { "FacilityId", reportSchedule.FacilityId }
                    }, reportSchedule.ReportEndDate, reportSchedule.Id.ToString(), ReportConstants.MeasureReportSubmissionScheduler.Group,
                        $"{reportSchedule.Id}-{reportSchedule.ReportEndDate}", cancellationToken);
                }
                catch (ObjectAlreadyExistsException)
                {
                    // The job and trigger use deterministic keys and are stored together by Quartz.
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
            catch (TimeoutException ex)
            {
                var exceptionMessage = $"Timeout exception encountered on {DateTime.UtcNow} for topics: [ReportScheduled] at offset: {result.TopicPartitionOffset}";
                var transientException = new TransientException(exceptionMessage, ex);
                _transientExceptionHandler.HandleException(result, transientException, facilityId);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _transientExceptionHandler.HandleException(result, ex, facilityId);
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

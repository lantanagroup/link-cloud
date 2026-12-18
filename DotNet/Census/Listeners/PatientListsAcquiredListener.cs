using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Messages;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Census.Application.Settings;
using LantanaGroup.Link.Shared.Application.Error;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Settings;
using System.Text;

namespace LantanaGroup.Link.Census.Listeners;

public class PatientListsAcquiredListener : KafkaListenerService<string, PatientListMessage>
{
    private readonly IKafkaConsumerFactory<string, PatientListMessage> _kafkaConsumerFactory;
    private readonly ILogger<PatientListsAcquiredListener> _logger;
    private readonly IDeadLetterExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage> _nonTransientExceptionHandler;
    private readonly ITransientExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage> _transientExceptionHandler;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEventProducerService<PatientEvent> _eventProducerService;

    public PatientListsAcquiredListener(
        ILogger<PatientListsAcquiredListener> logger,
        IKafkaConsumerFactory<string, PatientListMessage> kafkaConsumerFactory,
        IProducer<string, object> kafkaProducer,
        IDeadLetterExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage> nonTransientExceptionHandler,
        ITransientExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage> transientExceptionHandler,
        IServiceScopeFactory scopeFactory,
        IEventProducerService<PatientEvent> eventProducerService
        )
        : base(logger, nameof(KafkaTopic.PatientListsAcquired))
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _kafkaConsumerFactory = kafkaConsumerFactory ?? throw new ArgumentNullException(nameof(kafkaConsumerFactory));
        _eventProducerService = eventProducerService ?? throw new ArgumentNullException(nameof(eventProducerService));
        _nonTransientExceptionHandler = nonTransientExceptionHandler ?? throw new ArgumentNullException(nameof(nonTransientExceptionHandler));
        _transientExceptionHandler = transientExceptionHandler ?? throw new ArgumentNullException(nameof(transientExceptionHandler));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

        _transientExceptionHandler.Topic = nameof(KafkaTopic.PatientListsAcquired) + "-Retry";
        _nonTransientExceptionHandler.Topic = nameof(KafkaTopic.PatientListsAcquired) + "-Error";
    }

    /// <summary>
    /// Creates the Census consumer for the PatientListsAcquired topic.
    /// </summary>
    protected override IReadOnlyList<string> SubscriptionTopics => KafkaTopicNames.Subscription(TopicName, CensusConstants.ServiceName);

    protected override IConsumer<string, PatientListMessage> CreateConsumer()
    {
        var consumerConfig = new ConsumerConfig
        {
            GroupId = CensusConstants.ServiceName,
            EnableAutoCommit = false
        };

        return _kafkaConsumerFactory.CreateConsumer(consumerConfig);
    }

    /// <summary>
    /// Consumes one patient list message, routes a failure to the retry or error topic, and commits it.
    /// </summary>
    protected override async Task ConsumeOnceAsync(IConsumer<string, PatientListMessage> consumer,
                                                   CancellationToken cancellationToken)
    {
        IEnumerable<IBaseResponse>? responseMessages = null;
        ConsumeResult<string, PatientListMessage>? rawmessage = null;

        using var scope = _scopeFactory.CreateScope();

        await consumer.ConsumeWithInstrumentation((Func<ConsumeResult<string, PatientListMessage>?, CancellationToken, Task>)(async (result, consumeCancellationToken) =>
        {
            rawmessage = result;
            var accounted = false;

            try
            {
                if (rawmessage != null)
                {
                    //check raw message headers for 'X-Exception-Service', if it doesn't match what is in CensusConstants.ServiceName, then skip this message.
                    if (rawmessage.Message.Headers.TryGetLastBytes(KafkaConstants.HeaderConstants.ExceptionService, out var exceptionService))
                    {
                        //If retry event is not from the exception service, disregard the retry event
                        if (Encoding.UTF8.GetString(exceptionService) != CensusConstants.ServiceName)
                        {
                            _logger.LogWarning("({className}) is detecting that ({instanceServiceName}) is different from " +
                                               "the service that produced the message ({messageServiceName}). " +
                                               "Message will be disregarded.",
                                               nameof(PatientListsAcquiredListener),
                                               CensusConstants.ServiceName,
                                               Encoding.UTF8.GetString(exceptionService).SanitizeForLog());
                            accounted = true;
                            return;
                        }
                    }

                    if (rawmessage.Message.Value == null)
                    {
                        throw new DeadLetterException("Message value is null", new Exception("No message value provided. Unable to process message."));
                    }

                    var facilityId = KafkaIdentity.Facility(rawmessage.Message.Value.FacilityId, rawmessage.Key);
                    if (string.IsNullOrWhiteSpace(facilityId))
                    {
                        throw new DeadLetterException("FacilityId is null.", new MissingFacilityIdException("No Facility ID provided. Unable to process message."));
                    }

                    var msgValue = rawmessage.Message.Value;

                    try
                    {
                        var patientListService = scope.ServiceProvider.GetRequiredService<IPatientListService>();
                        responseMessages = await patientListService.ProcessLists(facilityId, rawmessage.Message.Value.PatientLists, consumeCancellationToken);

                        // Inject reportTrackingId into each PatientEvent
                        responseMessages = responseMessages.Select(resp =>
                        {
                            if (resp is PatientEventResponse per && per.PatientEvent != null)
                            {
                                if (rawmessage.Message.Value.PatientLists.Any(list => list.PatientIds.Contains(per.PatientEvent.PatientId)))
                                {
                                    per.PatientEvent.ReportTrackingId = rawmessage.Message.Value.ReportTrackingId;
                                }
                            }
                            return resp;
                        }).ToList();


                        if (responseMessages == null || !responseMessages.Any())
                        {
                            _logger.LogWarning("No response messages returned for facility {FacilityId}.",
                                               facilityId.SanitizeForLog());
                        }
                        else
                            await _eventProducerService.ProduceEventsAsync(facilityId, responseMessages, consumeCancellationToken);
                    }
                    catch (Exception ex) when (DatabaseTransientFailure.IsTransient(ex))
                    {
                        throw new TransientException("DB Error processing message: " + ex.Message, ex);
                    }
                    catch (ProduceException<string, List<PatientListItem>> ex)
                    {
                        throw new TransientException("Error producing message: " + ex.Message, ex);
                    }
                    catch (Exception ex) when (DatabaseTransientFailure.IsPermanentDatabaseFailure(ex))
                    {
                        throw new DeadLetterException("Error processing message: " + ex.Message, ex);
                    }
                    catch (Exception ex)
                    {
                        if (ex is DeadLetterException || ex is TransientException || ex is OperationCanceledException)
                            throw;

                        throw new TransientException("Error processing message: " + ex.Message, ex);
                    }
                }
                accounted = true;
            }
            catch (DeadLetterException ex)
            {
                _nonTransientExceptionHandler.Topic = KafkaTopicNames.Error(KafkaTopicNames.Main(rawmessage?.Topic ?? TopicName));
                accounted = await DeadLetterCommit.AccountAsync(
                    _nonTransientExceptionHandler.HandleException(rawmessage, ex, rawmessage.Key),
                    consumer, rawmessage, _logger, consumeCancellationToken);
            }
            catch (TransientException ex)
            {
                _transientExceptionHandler.Topic = KafkaTopicNames.Main(rawmessage?.Topic ?? TopicName) + "-Retry";
                _transientExceptionHandler.HandleException(rawmessage, ex, rawmessage.Key);
                accounted = true;
            }
            catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Failed to process Patient Event.");
                _transientExceptionHandler.Topic = KafkaTopicNames.Main(rawmessage?.Topic ?? TopicName) + "-Retry";
                _transientExceptionHandler.HandleException(rawmessage, ex, rawmessage.Message.Key);
                accounted = true;
            }
            finally
            {
                if (accounted && !consumeCancellationToken.IsCancellationRequested)
                    consumer.SafeCommit(rawmessage, _logger);
            }

        }), cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be consumed to the error topic and commits its offset; logs anything else.
    /// </summary>
    protected override Task HandleLoopErrorAsync(IConsumer<string, PatientListMessage> consumer,
                                                 Exception exception,
                                                 CancellationToken cancellationToken)
    {
        if (exception is not ConsumeException consumeException)
        {
            _logger.LogError(exception,
                             "Error consuming message for topics: [{subs}] at {dateTime}",
                             string.Join(", ", consumer.Subscription),
                             DateTime.UtcNow);
            consumer.SafeCommit(_logger);
            return Task.CompletedTask;
        }

        _logger.LogError(consumeException,
                         "Error consuming message for topics: [{subscriptions}] at {dateTime}",
                         string.Join(", ", consumer.Subscription),
                         DateTime.UtcNow);

        var key = consumeException.ConsumerRecord?.Message?.Key;
        var facilityId = key != null ? Encoding.UTF8.GetString(key) : "";

        _nonTransientExceptionHandler.HandleConsumeException(consumeException, facilityId);

        var offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
        var offsets = offset == null ? new List<TopicPartitionOffset>() : new List<TopicPartitionOffset> { offset };
        consumer.SafeCommit(offsets, _logger);
        return Task.CompletedTask;
    }
}

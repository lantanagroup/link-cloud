using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Listeners;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers Report listener startup configuration and how listeners handle errors outside message handling.
/// The shared loop itself is covered by KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportListenerLoopErrorTests
{
    private const string FacilityId = "facility-a";

    private static readonly IOptions<BlobStorageSettings> BlobSettings = Options.Create(new BlobStorageSettings
    {
        ConnectionString = "UseDevelopmentStorage=true",
        BlobContainerName = "internal"
    });

    private static readonly ServiceInformation Report = new() { ServiceConfigName = "Report" };

    [Fact]
    public async Task ReportStatusUpdated_StartsFromEarliestWhenPartitionHasNoCommittedOffset()
    {
        using var consumer = new ScriptedConsumer<ReportStatusUpdatedKey, ReportStatusUpdatedValue>();
        var factory = new Mock<IKafkaConsumerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>();
        factory.Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(), null, null))
            .Returns(consumer.Mock.Object);
        using var listener = new ReportStatusUpdatedListener(
            factory.Object,
            Mock.Of<IDeadLetterExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue>>(),
            Mock.Of<ITransientExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue>>(),
            Report,
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<ILogger<ReportStatusUpdatedListener>>());

        await consumer.RunAsync(listener);

        factory.Verify(mock => mock.CreateConsumer(
            It.Is<ConsumerConfig>(config => config.AutoOffsetReset == AutoOffsetReset.Earliest), null, null), Times.Once);
        consumer.Mock.Verify(mock => mock.Subscribe(It.Is<IEnumerable<string>>(topics => topics.SequenceEqual(new[] { nameof(KafkaTopic.ReportStatusUpdated), "ReportStatusUpdated-Redrive-Report" }))), Times.Once);
    }

    [Fact]
    public async Task ReportStatusUpdated_RecordCannotBeConsumed_DeadLettersWithoutFacilityAndCommitsNextOffset()
    {
        using var consumer = new ScriptedConsumer<ReportStatusUpdatedKey, ReportStatusUpdatedValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue>>();
        var topic = nameof(KafkaTopic.ReportStatusUpdated);
        var unreadable = WithFacilityHeader<ReportStatusUpdatedKey, ReportStatusUpdatedValue>(topic, 3);
        consumer.ThenThrow(unreadable);
        using var listener = new ReportStatusUpdatedListener(
            Factory(consumer),
            deadLetter.Object,
            Mock.Of<ITransientExceptionHandler<ReportStatusUpdatedListener, ReportStatusUpdatedKey, ReportStatusUpdatedValue>>(),
            Report,
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<ILogger<ReportStatusUpdatedListener>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(unreadable, string.Empty), Times.Once);
        var nextOffset = new TopicPartitionOffset(topic, 0, 4);
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
            offsets => offsets.Single().Equals(nextOffset))), Times.Once);
    }

    [Fact]
    public async Task GenerateReport_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacility()
    {
        using var consumer = new ScriptedConsumer<string, GenerateReportValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<GenerateReportListener, string, GenerateReportValue>>();
        var undeserializable = WithFacilityHeader<string, GenerateReportValue>("GenerateReportRequested", 3);
        consumer.ThenThrow(undeserializable);

        await consumer.RunAsync(CreateGenerateReportListener(consumer, deadLetter.Object));

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 3);
    }

    [Fact]
    public async Task GenerateReport_ClientError_LogsItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<string, GenerateReportValue>();
        var exceptionLogger = new Mock<IExceptionLogger<GenerateReportListener>>();
        var clientError = new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone"));
        consumer.ThenThrow(clientError);

        await consumer.RunAsync(CreateGenerateReportListener(
            consumer,
            Mock.Of<IDeadLetterExceptionHandler<GenerateReportListener, string, GenerateReportValue>>(),
            exceptionLogger.Object));

        exceptionLogger.Verify(logger => logger.Handle(clientError,
                                                       "Error encountered in GenerateReportListener",
                                                       LogLevel.Error,
                                                       null,
                                                       null),
                               Times.Once);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task PatientEvent_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacility()
    {
        using var consumer = new ScriptedConsumer<string, PatientEventValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue>>();
        var undeserializable = WithFacilityHeader<string, PatientEventValue>("PatientEvent", 4);
        consumer.ThenThrow(undeserializable);
        var listener = new PatientEventListener(
            Mock.Of<ILogger<PatientEventListener>>(),
            Factory(consumer),
            Mock.Of<ITransientExceptionHandler<PatientEventListener, string, PatientEventValue>>(),
            deadLetter.Object,
            Mock.Of<IExceptionLogger<PatientEventListener>>(),
            Mock.Of<IServiceScopeFactory>(),
            Report);

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 4);
    }

    [Fact]
    public async Task ReportScheduled_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacility()
    {
        using var consumer = new ScriptedConsumer<string, ReportScheduledValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ReportScheduledListener,
                                                               string,
                                                               ReportScheduledValue>>();
        var undeserializable = WithFacilityHeader<string, ReportScheduledValue>("ReportScheduled", 5);
        consumer.ThenThrow(undeserializable);
        var listener = new ReportScheduledListener(
            Mock.Of<ILogger<ReportScheduledListener>>(),
            Factory(consumer),
            Mock.Of<IQuartzJobHelper>(),
            Mock.Of<ITransientExceptionHandler<ReportScheduledListener, string, ReportScheduledValue>>(),
            deadLetter.Object,
            Mock.Of<IServiceScopeFactory>(),
            new BlobStorageService(BlobSettings),
            Report,
            Mock.Of<IExceptionLogger<ReportScheduledListener>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 5);
    }

    [Fact]
    public async Task ValidationComplete_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacility()
    {
        using var consumer = new ScriptedConsumer<string, ValidationCompleteValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ValidationCompleteListener,
                                                               string,
                                                               ValidationCompleteValue>>();
        var undeserializable = WithFacilityHeader<string, ValidationCompleteValue>("ValidationComplete", 6);
        consumer.ThenThrow(undeserializable);
        var scopeFactory = Mock.Of<IServiceScopeFactory>();
        var listener = new ValidationCompleteListener(
            Mock.Of<ILogger<ValidationCompleteListener>>(),
            Factory(consumer),
            Mock.Of<ITransientExceptionHandler<ValidationCompleteListener, string, ValidationCompleteValue>>(),
            deadLetter.Object,
            new SubmitPayloadProducer(scopeFactory,
                                      Mock.Of<IProducer<SubmitPayloadKey, SubmitPayloadValue>>(),
                                      Mock.Of<ILogger<SubmitPayloadProducer>>()),
            scopeFactory,
            Report,
            new BlobStorageService(BlobSettings),
            Mock.Of<IExceptionLogger<ValidationCompleteListener>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 6);
    }

    [Fact]
    public async Task PayloadSubmitted_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacility()
    {
        using var consumer = new ScriptedConsumer<PayloadSubmittedKey, PayloadSubmittedValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<PayloadSubmittedListener,
                                                               PayloadSubmittedKey,
                                                               PayloadSubmittedValue>>();
        var undeserializable = WithFacilityHeader<PayloadSubmittedKey, PayloadSubmittedValue>("PayloadSubmitted", 7);
        consumer.ThenThrow(undeserializable);
        var listener = new PayloadSubmittedListener(
            Factory(consumer),
            Mock.Of<ITransientExceptionHandler<PayloadSubmittedListener, PayloadSubmittedKey, PayloadSubmittedValue>>(),
            deadLetter.Object,
            Mock.Of<ILogger<PayloadSubmittedListener>>(),
            Mock.Of<IServiceScopeFactory>(),
            Report,
            Mock.Of<IExceptionLogger<PayloadSubmittedListener>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 7);
    }

    [Fact]
    public async Task MeasureReportGenerated_RecordCannotBeConsumed_DeadLettersItWithoutAFacility()
    {
        using var consumer = new ScriptedConsumer<string, MeasureReportGeneratedValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<MeasureReportGeneratedListener,
                                                               string,
                                                               MeasureReportGeneratedValue>>();
        var undeserializable = WithFacilityHeader<string, MeasureReportGeneratedValue>("MeasureReportGenerated", 8);
        consumer.ThenThrow(undeserializable);
        var scopeFactory = Mock.Of<IServiceScopeFactory>();
        var listener = new MeasureReportGeneratedListener(
            Mock.Of<ILogger<MeasureReportGeneratedListener>>(),
            Factory(consumer),
            Mock.Of<ITransientExceptionHandler<MeasureReportGeneratedListener, string, MeasureReportGeneratedValue>>(),
            deadLetter.Object,
            scopeFactory,
            Report,
            new ReadyForValidationProducer(Mock.Of<IProducer<string, ReadyForValidationValue>>(),
                                           scopeFactory,
                                           Mock.Of<ILogger<ReadyForValidationProducer>>()),
            Mock.Of<IExceptionLogger<MeasureReportGeneratedListener>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, string.Empty), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 8);
    }

    [Fact]
    public async Task MappingOutcome_RecordCannotBeConsumed_DeadLettersItForTheKeyFacility()
    {
        using var consumer = new ScriptedConsumer<string, MappingOutcomeEvaluatedValue>();
        var consumeHandler = new Mock<IDeadLetterExceptionHandler<MappingOutcomeListener, string, string>>();
        var key = JsonSerializer.SerializeToUtf8Bytes(new ResourceKey { FacilityId = FacilityId });
        var undeserializable = ScriptedConsumer<string, MappingOutcomeEvaluatedValue>
            .UndeserializableRecord("MappingOutcomeEvaluated", 9, key);
        consumer.ThenThrow(undeserializable);

        await consumer.RunAsync(CreateMappingOutcomeListener(consumer, consumeHandler.Object));

        consumeHandler.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        VerifyCommittedTheRecordsOwnOffset(consumer, 9);
    }

    [Fact]
    public async Task MappingOutcome_CancellationNotFromShutdown_IgnoresItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<string, MappingOutcomeEvaluatedValue>();
        var exceptionLogger = new Mock<IExceptionLogger<MappingOutcomeListener>>();
        consumer.ThenThrow(new OperationCanceledException());

        await consumer.RunAsync(CreateMappingOutcomeListener(
            consumer,
            Mock.Of<IDeadLetterExceptionHandler<MappingOutcomeListener, string, string>>(),
            exceptionLogger.Object));

        exceptionLogger.Verify(logger => logger.Handle(It.IsAny<Exception>(),
                                                       It.IsAny<string>(),
                                                       It.IsAny<LogLevel>(),
                                                       It.IsAny<string?>(),
                                                       It.IsAny<object?>()),
                               Times.Never);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private static ConsumeException WithFacilityHeader<TKey, TValue>(string topic, long offset)
    {
        var headers = new Headers
        {
            { KafkaConstants.HeaderConstants.ExceptionFacilityId, Encoding.UTF8.GetBytes(FacilityId) }
        };

        return ScriptedConsumer<TKey, TValue>.UndeserializableRecord(topic, offset, headers: headers);
    }

    private static GenerateReportListener CreateGenerateReportListener(
        ScriptedConsumer<string, GenerateReportValue> consumer,
        IDeadLetterExceptionHandler<GenerateReportListener, string, GenerateReportValue> deadLetter,
        IExceptionLogger<GenerateReportListener>? exceptionLogger = null)
    {
        var scopeFactory = Mock.Of<IServiceScopeFactory>();

        return new GenerateReportListener(
            Mock.Of<ILogger<GenerateReportListener>>(),
            Factory(consumer),
            Mock.Of<ITransientExceptionHandler<GenerateReportListener, string, GenerateReportValue>>(),
            deadLetter,
            scopeFactory,
            Mock.Of<IHttpClientFactory>(),
            Options.Create(new LinkTokenServiceSettings()),
            Mock.Of<ICreateSystemToken>(),
            Options.Create(new ServiceRegistry()),
            new DataAcquisitionRequestedProducer(scopeFactory,
                                                 Mock.Of<IProducer<string, DataAcquisitionRequestedValue>>()),
            Mock.Of<IProducer<string, EvaluationRequestedValue>>(),
            new BlobStorageService(BlobSettings),
            Report,
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions()),
            exceptionLogger ?? Mock.Of<IExceptionLogger<GenerateReportListener>>());
    }

    private static MappingOutcomeListener CreateMappingOutcomeListener(
        ScriptedConsumer<string, MappingOutcomeEvaluatedValue> consumer,
        IDeadLetterExceptionHandler<MappingOutcomeListener, string, string> consumeHandler,
        IExceptionLogger<MappingOutcomeListener>? exceptionLogger = null)
    {
        return new MappingOutcomeListener(
            Mock.Of<ILogger<MappingOutcomeListener>>(),
            Factory(consumer),
            Report,
            consumeHandler,
            Mock.Of<IDeadLetterExceptionHandler<MappingOutcomeListener, string, MappingOutcomeEvaluatedValue>>(),
            Mock.Of<ITransientExceptionHandler<MappingOutcomeListener, string, MappingOutcomeEvaluatedValue>>(),
            exceptionLogger ?? Mock.Of<IExceptionLogger<MappingOutcomeListener>>(),
            Mock.Of<IServiceScopeFactory>());
    }

    private static IKafkaConsumerFactory<TKey, TValue> Factory<TKey, TValue>(ScriptedConsumer<TKey, TValue> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<TKey, TValue>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<TKey>>(),
                                               It.IsAny<IDeserializer<TValue>>()))
            .Returns(consumer.Mock.Object);
        return factory.Object;
    }

    /// <summary>
    /// Checks that the listener committed the record's own offset, which is what the listeners commit today, so a
    /// restart reads that record again.
    /// </summary>
    private static void VerifyCommittedTheRecordsOwnOffset<TKey, TValue>(ScriptedConsumer<TKey, TValue> consumer,
                                                                         long offset)
    {
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == offset)),
                             Times.Once);
    }
}

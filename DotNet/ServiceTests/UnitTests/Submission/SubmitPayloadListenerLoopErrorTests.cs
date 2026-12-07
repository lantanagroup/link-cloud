using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Interfaces;
using LantanaGroup.Link.Submission.KafkaProducers;
using LantanaGroup.Link.Submission.Listeners;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Submission;

/// <summary>
/// Covers how the Submission listener handles an error outside message handling, including a missing topic, which
/// used to stop the service. The loop itself is covered by KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class SubmitPayloadListenerLoopErrorTests
{
    private readonly CapturingLogger<SubmitPayloadListener> _logger = new();
    private readonly Mock<IDeadLetterExceptionHandler<SubmitPayloadListener,
                                                      SubmitPayloadKey,
                                                      SubmitPayloadValue>> _deadLetter = new();

    [Fact]
    public async Task ExecuteAsync_TopicMissing_WaitsAndConsumesAgainWithoutStopping()
    {
        using var consumer = new ScriptedConsumer<SubmitPayloadKey, SubmitPayloadValue>();
        var missingTopic = new ConsumeException(new ConsumeResult<byte[], byte[]>(),
                                                new Error(ErrorCode.UnknownTopicOrPart));
        consumer.ThenThrow(missingTopic);

        await consumer.RunAsync(CreateListener(consumer));

        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("does not exist", error.Message);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
        _deadLetter.Verify(handler => handler.HandleConsumeException(It.IsAny<ConsumeException>(),
                                                                     It.IsAny<string>()),
                           Times.Never);
    }

    [Fact]
    public async Task ExecuteAsync_RecordCannotBeConsumed_DeadLettersItAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<SubmitPayloadKey, SubmitPayloadValue>();
        var undeserializable = ScriptedConsumer<SubmitPayloadKey, SubmitPayloadValue>
            .UndeserializableRecord("SubmitPayload", 8);
        consumer.ThenThrow(undeserializable);

        await consumer.RunAsync(CreateListener(consumer));

        _deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, It.IsAny<string>()),
                           Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == 8)),
                             Times.Once);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task Dispose_AfterTheLoopStopped_DoesNotCloseTheConsumerAgain()
    {
        using var consumer = new ScriptedConsumer<SubmitPayloadKey, SubmitPayloadValue>();
        var listener = CreateListener(consumer);
        await consumer.RunAsync(listener);

        listener.Dispose();

        consumer.Mock.Verify(mock => mock.Close(), Times.Once);
    }

    private SubmitPayloadListener CreateListener(ScriptedConsumer<SubmitPayloadKey, SubmitPayloadValue> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<SubmitPayloadKey, SubmitPayloadValue>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<SubmitPayloadKey>?>(),
                                               It.IsAny<IDeserializer<SubmitPayloadValue>?>()))
            .Returns(consumer.Mock.Object);

        return new SubmitPayloadListener(
            _logger,
            factory.Object,
            Mock.Of<ITransientExceptionHandler<SubmitPayloadListener, SubmitPayloadKey, SubmitPayloadValue>>(),
            _deadLetter.Object,
            Mock.Of<IStorageService>(),
            Mock.Of<ISubmissionServiceMetrics>(),
            new PayloadSubmittedProducer(Mock.Of<IProducer<PayloadSubmittedKey, PayloadSubmittedValue>>()),
            new SubmissionPatientStatusPublisher(
                new ReportStatusUpdatedProducer(Mock.Of<IProducer<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>()),
                Mock.Of<ILogger<SubmissionPatientStatusPublisher>>()),
            new AuditableEventOccurredProducer(Mock.Of<ILogger<AuditableEventOccurredProducer>>(),
                                               Mock.Of<IProducer<string, AuditEventMessage>>()),
            Options.Create(new ExternalBlobStorageSettings()))
        {
            MissingTopicRetryDelay = TimeSpan.Zero
        };
    }
}

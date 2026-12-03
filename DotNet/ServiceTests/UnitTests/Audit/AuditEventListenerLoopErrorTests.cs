using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.Audit.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Audit;

/// <summary>
/// Covers how the Audit listener handles an error outside message handling. The loop itself is covered by
/// KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class AuditEventListenerLoopErrorTests
{
    private const string FacilityId = "facility-a";

    private readonly CapturingLogger<AuditEventListener> _logger = new();
    private readonly Mock<IDeadLetterExceptionHandler<AuditEventListener, string, AuditEventMessage>> _deadLetter =
        new();

    [Fact]
    public async Task ExecuteAsync_RecordCannotBeConsumed_DeadLettersItForTheKeyFacilityAndCommitsPastIt()
    {
        using var consumer = new ScriptedConsumer<string, AuditEventMessage>();
        var undeserializable = ScriptedConsumer<string, AuditEventMessage>
            .UndeserializableRecord("AuditableEventOccurred", 6, Encoding.UTF8.GetBytes(FacilityId));
        consumer.ThenThrow(undeserializable);

        await consumer.RunAsync(CreateListener(consumer));

        _deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == 6)),
                             Times.Once);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAsync_ClientError_LogsItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<string, AuditEventMessage>();
        consumer.ThenThrow(new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));

        await consumer.RunAsync(CreateListener(consumer));

        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("outside message handling", error.Message);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private AuditEventListener CreateListener(ScriptedConsumer<string, AuditEventMessage> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<string, AuditEventMessage>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<string>>(),
                                               It.IsAny<IDeserializer<AuditEventMessage>>()))
            .Returns(consumer.Mock.Object);

        return new AuditEventListener(_logger,
                                      Mock.Of<IServiceScopeFactory>(),
                                      factory.Object,
                                      _deadLetter.Object,
                                      Mock.Of<ITransientExceptionHandler<AuditEventListener,
                                                                         string,
                                                                         AuditEventMessage>>());
    }
}

using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.Audit.Application.Interfaces;
using LantanaGroup.Link.Audit.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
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
    public async Task ExecuteAsync_RecordCannotBeConsumed_DeadLettersItForTheKeyFacilityAndCommitsItsOwnOffset()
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
        Assert.Contains("Kafka client error", error.Message);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ExecuteAsync_RetryCannotBePublished_StopsWithoutCommittingTheEvent()
    {
        using var consumer = new ScriptedConsumer<string, AuditEventMessage>();
        consumer.ThenReturn(new ConsumeResult<string, AuditEventMessage>
        {
            TopicPartitionOffset = new TopicPartitionOffset("AuditableEventOccurred", 0, 4),
            Message = new Message<string, AuditEventMessage>
            {
                Key = FacilityId,
                Value = new AuditEventMessage(),
                Headers = new Headers()
            }
        });
        var processor = new Mock<IAuditEventProcessor>();
        processor
            .Setup(mock => mock.ProcessAuditEvent(It.IsAny<ConsumeResult<string, AuditEventMessage>>(),
                                                  It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TransientException("database unavailable"));
        var retryFailure = new ProduceException<string, AuditEventMessage>(
            new Error(ErrorCode.Local_QueueFull, "queue full"),
            new DeliveryResult<string, AuditEventMessage>());
        var transient = new Mock<ITransientExceptionHandler<AuditEventListener, string, AuditEventMessage>>();
        transient
            .Setup(handler => handler.HandleException(It.IsAny<ConsumeResult<string, AuditEventMessage>>(),
                                                      It.IsAny<TransientException>(),
                                                      It.IsAny<string>()))
            .Throws(retryFailure);

        var thrown = await Assert.ThrowsAsync<ProduceException<string, AuditEventMessage>>(
            () => consumer.RunAsync(CreateListener(consumer, ScopeFactory(processor.Object), transient.Object)));

        Assert.Same(retryFailure, thrown);
        consumer.Mock.Verify(mock => mock.Commit(It.IsAny<ConsumeResult<string, AuditEventMessage>>()), Times.Never);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private static IServiceScopeFactory ScopeFactory(IAuditEventProcessor processor)
    {
        var provider = new Mock<IServiceProvider>();
        provider
            .Setup(mock => mock.GetService(typeof(IAuditEventProcessor)))
            .Returns(processor);
        var scope = new Mock<IServiceScope>();
        scope
            .Setup(mock => mock.ServiceProvider)
            .Returns(provider.Object);
        var factory = new Mock<IServiceScopeFactory>();
        factory
            .Setup(mock => mock.CreateScope())
            .Returns(scope.Object);
        return factory.Object;
    }

    private AuditEventListener CreateListener(
        ScriptedConsumer<string, AuditEventMessage> consumer,
        IServiceScopeFactory? scopeFactory = null,
        ITransientExceptionHandler<AuditEventListener, string, AuditEventMessage>? transient = null)
    {
        var factory = new Mock<IKafkaConsumerFactory<string, AuditEventMessage>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<string>>(),
                                               It.IsAny<IDeserializer<AuditEventMessage>>()))
            .Returns(consumer.Mock.Object);

        return new AuditEventListener(_logger,
                                      scopeFactory ?? Mock.Of<IServiceScopeFactory>(),
                                      factory.Object,
                                      _deadLetter.Object,
                                      transient ?? Mock.Of<ITransientExceptionHandler<AuditEventListener,
                                                                                      string,
                                                                                      AuditEventMessage>>());
    }
}

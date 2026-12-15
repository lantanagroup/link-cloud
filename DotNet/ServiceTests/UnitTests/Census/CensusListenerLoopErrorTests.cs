using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.Census.Application.Models.Messages;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Census.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Census;

/// <summary>
/// Covers how each Census listener handles an error outside message handling. The loop itself is covered by
/// KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class CensusListenerLoopErrorTests
{
    [Fact]
    public async Task ADTAcquired_RecordCannotBeConsumed_DeadLettersItAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<string, ADTAcquired>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>();
        var logger = new CapturingLogger<ADTAcquiredListener>();
        var undeserializable = ScriptedConsumer<string, ADTAcquired>.UndeserializableRecord("ADTAcquired", 5);
        consumer.ThenThrow(undeserializable);
        var listener = CreateAdtListener(consumer, logger, deadLetter.Object);

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, string.Empty), Times.Once);
        VerifyCommittedOffset(consumer, 5);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ADTAcquired_ClientError_LogsErrorCommitsAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<string, ADTAcquired>();
        var logger = new CapturingLogger<ADTAcquiredListener>();
        consumer.ThenThrow(new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));
        var listener = CreateAdtListener(
            consumer,
            logger,
            Mock.Of<IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>());

        await consumer.RunAsync(listener);

        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains(nameof(ADTAcquiredListener), error.Message);
        consumer.Mock.Verify(mock => mock.Commit(), Times.Once);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task CernerPatientsAcquired_RecordCannotBeConsumed_DeadLettersItAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<string, CernerPatientsAcquired>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<CernerPatientsAcquiredListener,
                                                               string,
                                                               CernerPatientsAcquired>>();
        var logger = new CapturingLogger<PatientListsAcquiredListener>();
        var undeserializable = ScriptedConsumer<string, CernerPatientsAcquired>
            .UndeserializableRecord("CernerPatientsAcquired", 7);
        consumer.ThenThrow(undeserializable);
        var listener = new CernerPatientsAcquiredListener(
            Factory(consumer),
            logger,
            deadLetter.Object,
            Mock.Of<ITransientExceptionHandler<CernerPatientsAcquiredListener, string, CernerPatientsAcquired>>(),
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<IEventProducerService<PatientEvent>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, string.Empty), Times.Once);
        VerifyCommittedOffset(consumer, 7);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task PatientListsAcquired_RecordCannotBeConsumed_DeadLettersItForItsFacilityAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<string, PatientListMessage>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<PatientListsAcquiredListener,
                                                               string,
                                                               PatientListMessage>>();
        var logger = new CapturingLogger<PatientListsAcquiredListener>();
        var undeserializable = ScriptedConsumer<string, PatientListMessage>
            .UndeserializableRecord("PatientListsAcquired", 9, Encoding.UTF8.GetBytes("facility-a"));
        consumer.ThenThrow(undeserializable);
        var listener = new PatientListsAcquiredListener(
            logger,
            Factory(consumer),
            Mock.Of<IProducer<string, object>>(),
            deadLetter.Object,
            Mock.Of<ITransientExceptionHandler<PatientListsAcquiredListener, string, PatientListMessage>>(),
            Mock.Of<IServiceScopeFactory>(),
            Mock.Of<IEventProducerService<PatientEvent>>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, "facility-a"), Times.Once);
        VerifyCommittedOffset(consumer, 9);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private static ADTAcquiredListener CreateAdtListener(
        ScriptedConsumer<string, ADTAcquired> consumer,
        ILogger<ADTAcquiredListener> logger,
        IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired> deadLetter)
    {
        return new ADTAcquiredListener(Factory(consumer),
                                       logger,
                                       deadLetter,
                                       Mock.Of<ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>(),
                                       Mock.Of<IServiceScopeFactory>(),
                                       Mock.Of<IEventProducerService<PatientEvent>>());
    }

    private static IKafkaConsumerFactory<string, TValue> Factory<TValue>(ScriptedConsumer<string, TValue> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<string, TValue>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<string>>(),
                                               It.IsAny<IDeserializer<TValue>>()))
            .Returns(consumer.Mock.Object);
        return factory.Object;
    }

    private static void VerifyCommittedOffset<TValue>(ScriptedConsumer<string, TValue> consumer, long offset)
    {
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == offset)),
                             Times.Once);
    }
}

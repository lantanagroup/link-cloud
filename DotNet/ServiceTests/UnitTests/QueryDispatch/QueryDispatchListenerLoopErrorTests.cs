using System.Text;
using Confluent.Kafka;
using LantanaGroup.Link.QueryDispatch.Application.Interfaces;
using LantanaGroup.Link.QueryDispatch.Application.Models;
using LantanaGroup.Link.QueryDispatch.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.QueryDispatch;

/// <summary>
/// Covers how each QueryDispatch listener handles an error outside message handling. The loop itself is covered by
/// KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class QueryDispatchListenerLoopErrorTests
{
    private const string FacilityId = "facility-a";

    [Fact]
    public async Task PatientEvent_RecordCannotBeConsumed_DeadLettersItForTheKeyFacilityAndCommits()
    {
        using var consumer = new ScriptedConsumer<string, PatientEventValue>();
        var consumeHandler = new Mock<IDeadLetterExceptionHandler<PatientEventListener, string, string>>();
        var undeserializable = ScriptedConsumer<string, PatientEventValue>
            .UndeserializableRecord("PatientEvent", 3, Encoding.UTF8.GetBytes(FacilityId));
        consumer.ThenThrow(undeserializable);
        var logger = new CapturingLogger<PatientEventListener>();

        await consumer.RunAsync(CreatePatientEventListener(consumer, logger, consumeHandler.Object));

        consumeHandler.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(), Times.Once);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task PatientEvent_ClientError_LogsItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<string, PatientEventValue>();
        consumer.ThenThrow(new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));
        var logger = new CapturingLogger<PatientEventListener>();

        await consumer.RunAsync(CreatePatientEventListener(
            consumer,
            logger,
            Mock.Of<IDeadLetterExceptionHandler<PatientEventListener, string, string>>()));

        var error = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("Kafka client error", error.Message);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    /// <summary>
    /// The listener used to raise an audit event of its own here, and a failure to produce it stopped the consumer.
    /// LEGLINK-1338 removed that event, so an unexpected failure is dead-lettered and the consumer carries on.
    /// </summary>
    [Fact]
    public async Task PatientEvent_UnexpectedFailure_DeadLettersTheRecordAndCommits()
    {
        using var consumer = new ScriptedConsumer<string, PatientEventValue>();
        consumer.ThenReturn(new ConsumeResult<string, PatientEventValue>
        {
            TopicPartitionOffset = new TopicPartitionOffset("PatientEvent", 0, 7),
            Message = new Message<string, PatientEventValue>
            {
                Key = FacilityId,
                Value = new PatientEventValue(),
                Headers = new Headers()
            }
        });
        var deadLetter = new Mock<IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue>>();
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, PatientEventValue>>(), It.IsAny<Exception>(), It.IsAny<string>())).Returns(true);
        deadLetter.Setup(h => h.HandleException(It.IsAny<ConsumeResult<string, PatientEventValue>>(), It.IsAny<DeadLetterException>(), It.IsAny<string>())).Returns(true);
        var logger = new CapturingLogger<PatientEventListener>();

        //nothing is registered in the mocked scope, so handling fails with an error the listener does not expect
        var listener = CreatePatientEventListener(
            consumer,
            logger,
            Mock.Of<IDeadLetterExceptionHandler<PatientEventListener, string, string>>(),
            deadLetter.Object);

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleException(
                              It.IsAny<ConsumeResult<string, PatientEventValue>>(),
                              It.IsAny<DeadLetterException>(),
                              FacilityId),
                          Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(), Times.Once);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error
                                                 && entry.Message.Contains("Failed to process Patient Event"));
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ReportScheduled_RecordCannotBeConsumed_DeadLettersItForTheHeaderFacilityAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<string, ReportScheduledValue>();
        var deadLetter = new Mock<IDeadLetterExceptionHandler<ReportScheduledEventListener,
                                                               string,
                                                               ReportScheduledValue>>();
        var headers = new Headers
        {
            { KafkaConstants.HeaderConstants.ExceptionFacilityId, Encoding.UTF8.GetBytes(FacilityId) }
        };
        var undeserializable = ScriptedConsumer<string, ReportScheduledValue>
            .UndeserializableRecord("ReportScheduled", 5, headers: headers);
        consumer.ThenThrow(undeserializable);
        var logger = new CapturingLogger<ReportScheduledEventListener>();
        var listener = new ReportScheduledEventListener(
            logger,
            Factory(consumer),
            Mock.Of<IQueryDispatchFactory>(),
            deadLetter.Object,
            Mock.Of<IDeadLetterExceptionHandler<ReportScheduledEventListener, string, string>>(),
            Mock.Of<IServiceScopeFactory>());

        await consumer.RunAsync(listener);

        deadLetter.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == 5)),
                             Times.Once);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    private static PatientEventListener CreatePatientEventListener(
        ScriptedConsumer<string, PatientEventValue> consumer,
        ILogger<PatientEventListener> logger,
        IDeadLetterExceptionHandler<PatientEventListener, string, string> consumeHandler,
        IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue>? deadLetterHandler = null)
    {
        return new PatientEventListener(
            logger,
            Factory(consumer),
            Mock.Of<IQueryDispatchFactory>(),
            deadLetterHandler ?? Mock.Of<IDeadLetterExceptionHandler<PatientEventListener, string, PatientEventValue>>(),
            consumeHandler,
            Mock.Of<ITransientExceptionHandler<PatientEventListener, string, PatientEventValue>>(),
            Mock.Of<IServiceScopeFactory>());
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
}

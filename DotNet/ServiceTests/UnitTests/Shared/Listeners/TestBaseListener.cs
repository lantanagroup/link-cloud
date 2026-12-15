using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.Extensions.Logging;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared.Listeners;

/// <summary>
/// The smallest BaseListener: string messages keyed by facility id, recording each value it is handed.
/// </summary>
internal sealed class TestBaseListener : BaseListener<string, string, string, string, string>
{
    /// <summary>
    /// Creates the listener with the handler doubles a test checks.
    /// </summary>
    public TestBaseListener(ILogger<BaseListener<string, string, string, string, string>> logger,
                            IKafkaConsumerFactory<string, string> kafkaConsumerFactory,
                            IDeadLetterExceptionHandler<string, string, string> deadLetterExceptionHandler,
                            ITransientExceptionHandler<string, string, string> transientExceptionHandler)
        : base(logger,
               kafkaConsumerFactory,
               deadLetterExceptionHandler,
               deadLetterExceptionHandler,
               transientExceptionHandler,
               new ServiceInformation { ServiceConfigName = "TestService" })
    {
    }

    /// <summary>
    /// Every message value handed to <see cref="ExecuteListenerAsync"/>, in order.
    /// </summary>
    public List<string> HandledValues { get; } = [];

    protected override ConsumerConfig CreateConsumerConfig()
    {
        return new ConsumerConfig { GroupId = "TestService" };
    }

    protected override string ExtractFacilityId(ConsumeResult<string, string> consumeResult)
    {
        return consumeResult.Message.Key;
    }

    protected override string ExtractCorrelationId(ConsumeResult<string, string> consumeResult)
    {
        return string.Empty;
    }

    protected override Task ExecuteListenerAsync(ConsumeResult<string, string> consumeResult,
                                                 CancellationToken cancellationToken = default)
    {
        HandledValues.Add(consumeResult.Message.Value);
        return Task.CompletedTask;
    }
}

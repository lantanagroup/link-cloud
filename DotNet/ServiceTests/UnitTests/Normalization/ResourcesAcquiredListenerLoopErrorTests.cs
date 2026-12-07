using System.Text.Json;
using Confluent.Kafka;
using LantanaGroup.Link.Normalization.Application.Models.Messages;
using LantanaGroup.Link.Normalization.Application.Services;
using LantanaGroup.Link.Normalization.Application.Services.Operations;
using LantanaGroup.Link.Normalization.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.Shared.Auditing;
using UnitTests.Shared.Listeners;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Normalization;

/// <summary>
/// Covers how the Normalization listener handles an error outside message handling. The loop itself is covered by
/// KafkaListenerServiceTests.
/// </summary>
[Trait("Category", "UnitTests")]
public class ResourcesAcquiredListenerLoopErrorTests
{
    private const string FacilityId = "facility-a";

    private readonly CapturingLogger<ResourcesAcquiredListener> _logger = new();
    private readonly Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, string>> _consumeHandler =
        new();

    [Fact]
    public async Task ExecuteAsync_RecordCannotBeConsumed_DeadLettersItForTheKeyFacilityAndCommitsItsOwnOffset()
    {
        using var consumer = new ScriptedConsumer<ResourceKey, ResourcesAcquiredValue>();
        var key = JsonSerializer.SerializeToUtf8Bytes(new ResourceKey { FacilityId = FacilityId });
        var undeserializable = ScriptedConsumer<ResourceKey, ResourcesAcquiredValue>
            .UndeserializableRecord("ResourcesAcquired", 2, key);
        consumer.ThenThrow(undeserializable);

        await consumer.RunAsync(CreateListener(consumer));

        _consumeHandler.Verify(handler => handler.HandleConsumeException(undeserializable, FacilityId), Times.Once);
        consumer.Mock.Verify(mock => mock.Commit(It.Is<IEnumerable<TopicPartitionOffset>>(
                                                     offsets => offsets.Single().Offset.Value == 2)),
                             Times.Once);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Critical);
    }

    [Fact]
    public async Task ExecuteAsync_CancellationNotFromShutdown_IgnoresItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<ResourceKey, ResourcesAcquiredValue>();
        consumer.ThenThrow(new OperationCanceledException());

        await consumer.RunAsync(CreateListener(consumer));

        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Error);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task ExecuteAsync_ClientError_LogsItAndConsumesAgain()
    {
        using var consumer = new ScriptedConsumer<ResourceKey, ResourcesAcquiredValue>();
        consumer.ThenThrow(new KafkaException(new Error(ErrorCode.Local_Transport, "broker gone")));

        await consumer.RunAsync(CreateListener(consumer));

        var error = Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
        Assert.Contains("Kafka client error", error.Message);
        consumer.Mock.Verify(mock => mock.Consume(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    private ResourcesAcquiredListener CreateListener(ScriptedConsumer<ResourceKey, ResourcesAcquiredValue> consumer)
    {
        var factory = new Mock<IKafkaConsumerFactory<ResourceKey, ResourcesAcquiredValue>>();
        factory
            .Setup(mock => mock.CreateConsumer(It.IsAny<ConsumerConfig>(),
                                               It.IsAny<IDeserializer<ResourceKey>>(),
                                               It.IsAny<IDeserializer<ResourcesAcquiredValue>>()))
            .Returns(consumer.Mock.Object);
        var codeMaps = new CodeMapOperationService(Mock.Of<ILogger<CodeMapOperationService>>());

        return new ResourcesAcquiredListener(
            _logger,
            new ServiceInformation { ServiceConfigName = "Normalization" },
            Mock.Of<IServiceScopeFactory>(),
            factory.Object,
            _consumeHandler.Object,
            Mock.Of<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>(),
            Mock.Of<ITransientExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>(),
            Mock.Of<INormalizationServiceMetrics>(),
            Mock.Of<IProducer<ResourceKey, ResourcesNormalizedValue>>(),
            new CopyPropertyOperationService(Mock.Of<ILogger<CopyPropertyOperationService>>()),
            codeMaps,
            new HSLOCMapOperationService(Mock.Of<ILogger<HSLOCMapOperationService>>(), codeMaps),
            new ConditionalTransformOperationService(Mock.Of<ILogger<ConditionalTransformOperationService>>()),
            new CopyLocationOperationService(Mock.Of<ILogger<CopyLocationOperationService>>()),
            new CopyLocationAliasToTypeIterativelyOperationService(
                Mock.Of<ILogger<CopyLocationAliasToTypeIterativelyOperationService>>()),
            new RemoveExtensionsOperationService(Mock.Of<ILogger<RemoveExtensionsOperationService>>()),
            Mock.Of<IResourceCache>(),
            Mock.Of<IResourceCachePurger>(),
            Mock.Of<IOptionsMonitor<TelemetrySettings>>(),
            Mock.Of<IProducer<ResourceKey, MappingOutcomeEvaluatedValue>>(),
            Mock.Of<INormalizationStatusPublisher>());
    }
}

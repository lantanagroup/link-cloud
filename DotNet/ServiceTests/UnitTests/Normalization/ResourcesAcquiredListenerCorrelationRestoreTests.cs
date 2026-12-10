using Confluent.Kafka;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Normalization.Application.Models.Messages;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business.Query;
using LantanaGroup.Link.Normalization.Application.Services;
using LantanaGroup.Link.Normalization.Application.Services.Operations;
using LantanaGroup.Link.Normalization.Application.Settings;
using LantanaGroup.Link.Normalization.Domain.Queries;
using LantanaGroup.Link.Normalization.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Exceptions;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Models.ResourceCache;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Text;
using FhirResourceType = Hl7.Fhir.Model.ResourceType;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Normalization;

/// <summary>
/// The initial and supplemental query plans are disjoint, so the record a measure is evaluated
/// against exists only as the accumulation of both passes in one correlation cache entry. The cache
/// can evict that entry while the supplemental acquisition runs, and an append to an evicted entry
/// recreates it holding only the supplemental resources - non-empty, so it reads as complete and
/// shadows the durable copy that is. Reading it first restores it from durable storage.
/// </summary>
[Trait("Category", "UnitTests")]
public class ResourcesAcquiredListenerCorrelationRestoreTests
{
    private const string FacilityId = "facility-1";
    private const string PatientId = "patient-1";
    private const string CorrelationId = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly string PatientCacheKey = $"{CorrelationId}:Patient";

    [Fact]
    public async Task ProcessMessageAsync_SupplementalPass_ReadsTheCorrelationEntryBeforeAppending()
    {
        var resourceCache = BuildResourceCache();
        var listener = BuildListener(resourceCache);

        await listener.ProcessMessageAsync(BuildConsumeResult("Supplemental"), CancellationToken.None);

        // The bare correlation id, not the typed acquisition key. The read is the restore: a miss
        // falls through to durable storage and repopulates the cache from it.
        resourceCache.Verify(
            item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_InitialPass_DoesNotReadTheCorrelationEntry()
    {
        var resourceCache = BuildResourceCache();
        var listener = BuildListener(resourceCache);

        await listener.ProcessMessageAsync(BuildConsumeResult("Initial"), CancellationToken.None);

        // Nothing has written this correlation yet, so there is nothing to restore and the read
        // would be a guaranteed miss on every acquisition.
        resourceCache.Verify(
            item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_RestoreFails_StillProcessesTheMessage()
    {
        var resourceCache = BuildResourceCache();
        resourceCache
            .Setup(item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("cache down"));

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer);

        await listener.ProcessMessageAsync(BuildConsumeResult("Supplemental"), CancellationToken.None);

        // Durable storage still holds both passes, so a failed restore is worth a warning and
        // nothing more. Failing the message would retry an acquisition that already succeeded.
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_SupplementalEntryWithoutDurableCount_WritesItDurablyBeforeAppending()
    {
        // An entry the previous release wrote lives in the cache only and carries no count. Reads trust
        // it as whole, so without this durable storage would end up holding only the supplemental pass.
        var resourceCache = BuildResourceCache();
        resourceCache
            .Setup(item => item.IsEntryCompleteAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        resourceCache
            .Setup(item => item.GetDurableResourceCountAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DurableResourceCount.NotRecorded);

        var appended = new List<string>();
        resourceCache
            .Setup(item => item.AppendResourcesAsync(
                CorrelationId,
                It.IsAny<List<DomainResource>>(),
                It.IsAny<FhirResourceType>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, List<DomainResource>, FhirResourceType, CancellationToken>(
                (_, resources, _, _) => appended.AddRange(
                    resources.Select(resource => resource.TypeName + "/" + resource.Id)))
            .Returns(Task.CompletedTask);

        var listener = BuildListener(resourceCache);

        await listener.ProcessMessageAsync(BuildConsumeResult("Supplemental"), CancellationToken.None);

        // The initial pass first, then this pass, so the durable copy accumulates both.
        Assert.Equal(["Encounter/encounter-1", $"Patient/{PatientId}"], appended);
        resourceCache.Verify(
            item => item.WaitForDurableAsync(
                It.Is<IEnumerable<string>>(keys => keys.Single() == CorrelationId), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_SupplementalEntryWithDurableCount_DoesNotRewriteIt()
    {
        var resourceCache = BuildResourceCache();
        resourceCache
            .Setup(item => item.IsEntryCompleteAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        resourceCache
            .Setup(item => item.GetDurableResourceCountAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DurableResourceCount.Of(1));

        var listener = BuildListener(resourceCache);

        await listener.ProcessMessageAsync(BuildConsumeResult("Supplemental"), CancellationToken.None);

        // A recorded count means a durable write landed for the entry, so only this pass is appended.
        resourceCache.Verify(
            item => item.AppendResourcesAsync(
                CorrelationId,
                It.IsAny<List<DomainResource>>(),
                It.IsAny<FhirResourceType>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_UncountedEntryCannotBeWrittenDurably_FailsTheMessage()
    {
        var resourceCache = BuildResourceCache();
        resourceCache
            .Setup(item => item.IsEntryCompleteAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        resourceCache
            .Setup(item => item.GetDurableResourceCountAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DurableResourceCount.NotRecorded);
        resourceCache
            .Setup(item => item.WaitForDurableAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ResourceCacheDurabilityException("blob storage down"));

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer);

        // Unlike a failed restore, carrying on here would leave the durable copy without the initial pass.
        await Assert.ThrowsAsync<ResourceCacheDurabilityException>(
            () => listener.ProcessMessageAsync(BuildConsumeResult("Supplemental"), CancellationToken.None));
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static Mock<IResourceCache> BuildResourceCache()
    {
        var resourceCache = new Mock<IResourceCache>();

        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Patient { Id = PatientId }]);
        resourceCache
            .Setup(item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Encounter { Id = "encounter-1" }]);

        return resourceCache;
    }

    private static ResourcesAcquiredListener BuildListener(
        Mock<IResourceCache> resourceCache,
        Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>? producer = null)
    {
        producer ??= new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();

        var sequenceQueries = new Mock<IOperationSequenceQueries>();
        sequenceQueries
            .Setup(item => item.Search(
                It.IsAny<OperationSequenceSearchModel>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<OperationSequenceModel>());

        var services = new ServiceCollection();
        services.AddSingleton(sequenceQueries.Object);
        var serviceProvider = services.BuildServiceProvider();

        var scope = new Mock<IServiceScope>();
        scope.SetupGet(item => item.ServiceProvider).Returns(serviceProvider);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(item => item.CreateScope()).Returns(scope.Object);

        var deadLetterHandler = new Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>();
        deadLetterHandler.SetupProperty(item => item.Topic);
        var transientHandler = new Mock<ITransientExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>();
        transientHandler.SetupProperty(item => item.Topic);
        var consumeExceptionHandler = new Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, string>>();
        consumeExceptionHandler.SetupProperty(item => item.Topic);

        var telemetrySettings = new Mock<IOptionsMonitor<TelemetrySettings>>();
        telemetrySettings.SetupGet(x => x.CurrentValue).Returns(new TelemetrySettings { PatientTags = false });

        return new ResourcesAcquiredListener(
            Mock.Of<ILogger<ResourcesAcquiredListener>>(),
            new ServiceInformation { ServiceConfigName = "Normalization" },
            scopeFactory.Object,
            Mock.Of<IKafkaConsumerFactory<ResourceKey, ResourcesAcquiredValue>>(),
            consumeExceptionHandler.Object,
            deadLetterHandler.Object,
            transientHandler.Object,
            Mock.Of<INormalizationServiceMetrics>(),
            producer.Object,
            new CopyPropertyOperationService(Mock.Of<ILogger<CopyPropertyOperationService>>()),
            new CodeMapOperationService(Mock.Of<ILogger<CodeMapOperationService>>()),
            new HSLOCMapOperationService(Mock.Of<ILogger<HSLOCMapOperationService>>(),
                new CodeMapOperationService(Mock.Of<ILogger<CodeMapOperationService>>())),
            new ConditionalTransformOperationService(Mock.Of<ILogger<ConditionalTransformOperationService>>()),
            new CopyLocationOperationService(Mock.Of<ILogger<CopyLocationOperationService>>()),
            new CopyLocationAliasToTypeIterativelyOperationService(Mock.Of<ILogger<CopyLocationAliasToTypeIterativelyOperationService>>()),
            new RemoveExtensionsOperationService(Mock.Of<ILogger<RemoveExtensionsOperationService>>()),
            resourceCache.Object,
            Mock.Of<IResourceCachePurger>(),
            telemetrySettings.Object,
            new Mock<IProducer<ResourceKey, MappingOutcomeEvaluatedValue>>().Object,
            Mock.Of<INormalizationStatusPublisher>());
    }

    private static ConsumeResult<ResourceKey, ResourcesAcquiredValue> BuildConsumeResult(string queryType)
    {
        var headers = new Headers
        {
            new Header(NormalizationConstants.HeaderNames.CorrelationId, Encoding.UTF8.GetBytes(CorrelationId))
        };

        return new ConsumeResult<ResourceKey, ResourcesAcquiredValue>
        {
            Topic = "ResourcesAcquired",
            Partition = new Partition(0),
            Offset = new Offset(0),
            Message = new Message<ResourceKey, ResourcesAcquiredValue>
            {
                Headers = headers,
                Key = new ResourceKey { FacilityId = FacilityId, PatientId = PatientId },
                Value = new ResourcesAcquiredValue
                {
                    QueryType = queryType,
                    ReportableEvent = "Adhoc",
                    ScheduledReports = new List<ScheduledReport> { new() { ReportTrackingId = "tracking-1" } },
                    CacheKeys = new List<string> { PatientCacheKey }
                }
            }
        };
    }
}

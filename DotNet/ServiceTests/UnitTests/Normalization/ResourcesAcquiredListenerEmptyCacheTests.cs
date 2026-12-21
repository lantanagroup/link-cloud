using Confluent.Kafka;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Normalization.Application.Models.Messages;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business.Query;
using LantanaGroup.Link.Normalization.Application.Services;
using LantanaGroup.Link.Normalization.Application.Services.Operations;
using LantanaGroup.Link.Normalization.Application.Settings;
using LantanaGroup.Link.Normalization.Domain.Queries;
using LantanaGroup.Link.Normalization.Domain.Managers;
using LantanaGroup.Link.Normalization.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging;
using Moq;
using System.Text;
using FhirResourceType = Hl7.Fhir.Model.ResourceType;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Normalization;

/// <summary>
/// Data Acquisition lists a cache key only when that key currently has resources.
/// An empty listed key is a producer defect and is dead-lettered (not retried).
/// </summary>
[Trait("Category", "UnitTests")]
public class ResourcesAcquiredListenerEmptyCacheTests
{
    private const string FacilityId = "facility-1";
    private const string PatientId = "patient-1";
    private const string CorrelationId = "3fa85f64-5717-4562-b3fc-2c963f66afa6";
    private static readonly string PatientCacheKey = $"{CorrelationId}:Patient";
    private static readonly string EncounterCacheKey = $"{CorrelationId}:Encounter";

    [Fact]
    public async Task ProcessMessageAsync_ListedCacheKeyEmpty_ThrowsDeadLetterAndDoesNotDeleteOrProduce()
    {
        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        // An empty correlation entry too, so this is a producer defect rather than a redelivery of a
        // message that was already normalized (see ResourcesAcquiredListenerRedeliveryTests).
        resourceCache
            .Setup(item => item.HasResourcesAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer);

        var ex = await Assert.ThrowsAsync<DeadLetterException>(() =>
            listener.ProcessMessageAsync(BuildConsumeResult([PatientCacheKey]), CancellationToken.None));

        Assert.Contains("contained no resources", ex.Message);
        Assert.Contains(PatientCacheKey, ex.Message);
        resourceCache.Verify(
            item => item.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        resourceCache.Verify(
            item => item.AppendResourcesAsync(
                It.IsAny<string>(),
                It.IsAny<List<DomainResource>>(),
                It.IsAny<FhirResourceType>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_ListedCacheKeyEmptiedAfterAbort_PurgesAndDoesNotDeadLetter()
    {
        // The opening check runs before the key is read. The abort lands, and the purge empties the key,
        // before this pass observes it.
        var reads = 0;
        var abort = new Mock<IPipelineAbortRegistry>();
        abort
            .Setup(item => item.IsAbortedAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => reads > 0);

        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .Callback(() => reads++)
            .ReturnsAsync([]);
        resourceCache
            .Setup(item => item.HasResourcesAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var purger = new Mock<IResourceCachePurger>();
        var status = new Mock<INormalizationStatusPublisher>();
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer, abort.Object, purger.Object, statusPublisher: status.Object);

        await listener.ProcessMessageAsync(BuildConsumeResult([PatientCacheKey]), CancellationToken.None);

        purger.Verify(
            item => item.PurgeAsync(
                It.Is<ResourcesAcquiredValue>(value => value.CacheKeys.Contains(CorrelationId)),
                "pipeline aborted",
                It.IsAny<CancellationToken>()),
            Times.Once);
        status.VerifyNoOtherCalls();
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_SupplementalEmptySourceAndPopulatedCorrelationAfterAbort_PurgesInsteadOfAcknowledging()
    {
        // The opening check runs before the restore. The abort then lands and the purge empties the
        // source key. The supplemental restore puts the bare correlation key back, which is the same
        // shape as an already-normalized redelivery. That shortcut must not keep the restored resources.
        var abortChecks = 0;
        var abort = new Mock<IPipelineAbortRegistry>();
        abort
            .Setup(item => item.IsAbortedAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++abortChecks > 2);

        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.IsEntryCompleteAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        resourceCache
            .Setup(item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Patient { Id = PatientId }]);
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        resourceCache
            .Setup(item => item.HasResourcesAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var purger = new Mock<IResourceCachePurger>();
        var status = new Mock<INormalizationStatusPublisher>();
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer, abort.Object, purger.Object, statusPublisher: status.Object);
        var message = BuildConsumeResult([PatientCacheKey]);
        message.Message.Value.QueryType = "Supplemental";

        await listener.ProcessMessageAsync(message, CancellationToken.None);

        resourceCache.Verify(
            item => item.GetAsync(CorrelationId, It.IsAny<CancellationToken>()),
            Times.Once);
        purger.Verify(
            item => item.PurgeAsync(
                It.Is<ResourcesAcquiredValue>(value => value.CacheKeys.Contains(CorrelationId)),
                "pipeline aborted",
                It.IsAny<CancellationToken>()),
            Times.Once);
        resourceCache.Verify(
            item => item.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        status.VerifyNoOtherCalls();
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_ListedCacheKeyPopulated_CopiesThenDeletesSourceKey()
    {
        var patient = new Patient { Id = "patient-1" };
        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([patient]);
        resourceCache
            .Setup(item => item.AppendResourcesAsync(
                CorrelationId,
                It.IsAny<List<DomainResource>>(),
                FhirResourceType.Patient,
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        resourceCache
            .Setup(item => item.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        producer
            .Setup(item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeliveryResult<ResourceKey, ResourcesNormalizedValue>());

        var listener = BuildListener(resourceCache, producer);

        await listener.ProcessMessageAsync(BuildConsumeResult([PatientCacheKey]), CancellationToken.None);

        resourceCache.Verify(
            item => item.AppendResourcesAsync(
                CorrelationId,
                It.Is<List<DomainResource>>(resources => resources.Count == 1),
                FhirResourceType.Patient,
                It.IsAny<CancellationToken>()),
            Times.Once);
        resourceCache.Verify(
            item => item.DeleteAsync(
                It.Is<List<string>>(keys => keys.Count == 1 && keys[0] == PatientCacheKey),
                It.IsAny<CancellationToken>()),
            Times.Once);
        producer.Verify(
            item => item.ProduceAsync(
                KafkaTopic.ResourcesNormalized.ToString(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_MixedKeys_ThrowsDeadLetterAndDoesNotProduce()
    {
        var patient = new Patient { Id = "patient-1" };
        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(PatientCacheKey))
            .Returns(FhirResourceType.Patient);
        resourceCache
            .Setup(item => item.GetResourceTypeByCacheKey(EncounterCacheKey))
            .Returns(FhirResourceType.Encounter);
        resourceCache
            .Setup(item => item.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([patient]);
        resourceCache
            .Setup(item => item.GetAsync(EncounterCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        resourceCache
            .Setup(item => item.HasResourcesAsync(CorrelationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer);

        var ex = await Assert.ThrowsAsync<DeadLetterException>(() =>
            listener.ProcessMessageAsync(
                BuildConsumeResult([PatientCacheKey, EncounterCacheKey]),
                CancellationToken.None));

        Assert.Contains(EncounterCacheKey, ex.Message);
        resourceCache.Verify(
            item => item.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_NoCacheKeys_ProducesWithoutRetry()
    {
        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        producer
            .Setup(item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeliveryResult<ResourceKey, ResourcesNormalizedValue>());

        var listener = BuildListener(resourceCache, producer);

        await listener.ProcessMessageAsync(BuildConsumeResult([]), CancellationToken.None);

        resourceCache.Verify(
            item => item.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        producer.Verify(
            item => item.ProduceAsync(
                KafkaTopic.ResourcesNormalized.ToString(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_AbortedFacility_PurgesCacheAndDoesNotProduce()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        await abort.AbortAsync(FacilityId, reportId: null, TimeSpan.FromDays(14));

        var purger = new Mock<IResourceCachePurger>();
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var resourceCache = new Mock<IResourceCache>();
        var listener = BuildListener(resourceCache, producer, abort, purger.Object);

        await listener.ProcessMessageAsync(BuildConsumeResult([PatientCacheKey]), CancellationToken.None);

        purger.Verify(
            item => item.PurgeAsync(It.IsAny<ResourcesAcquiredValue>(), "pipeline aborted", It.IsAny<CancellationToken>()),
            Times.Once);
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        resourceCache.Verify(
            item => item.GetAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_ReportAbortedWhileNormalizing_PurgesCacheAfterTheWritesAreDurableAndDoesNotProduce()
    {
        // The abort lands after the check at the top of the message but before the pass finishes, as it does when
        // an abort's cache purge has already run.
        var aborted = false;
        var abort = new Mock<IPipelineAbortRegistry>();
        abort
            .Setup(item => item.IsAbortedAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => aborted);

        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.WaitForDurableAsync(
                It.IsAny<IEnumerable<string>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .Callback(() => aborted = true)
            .Returns(Task.CompletedTask);
        var purger = new Mock<IResourceCachePurger>();
        var status = new Mock<INormalizationStatusPublisher>();
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var listener = BuildListener(resourceCache, producer, abort.Object, purger.Object, statusPublisher: status.Object);

        await listener.ProcessMessageAsync(BuildConsumeResult([]), CancellationToken.None);

        purger.Verify(
            item => item.PurgeAsync(
                It.Is<ResourcesAcquiredValue>(value => value.CacheKeys.Contains(CorrelationId)),
                "pipeline aborted",
                It.IsAny<CancellationToken>()),
            Times.Once);
        resourceCache.Verify(
            item => item.WaitForDurableAsync(
                It.IsAny<IEnumerable<string>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()),
            Times.Once);
        status.VerifyNoOtherCalls();
        producer.Verify(
            item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_OnlyOneOfTwoReportsAbortedWhileNormalizing_KeepsTheCacheAndProduces()
    {
        // The correlation still serves the other report, so its cache is not removed.
        var abortedReports = new HashSet<string>();
        var abort = new Mock<IPipelineAbortRegistry>();
        abort
            .Setup(item => item.IsAbortedAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string? _, string? reportId, CancellationToken _) => reportId != null && abortedReports.Contains(reportId));

        var resourceCache = new Mock<IResourceCache>();
        resourceCache
            .Setup(item => item.WaitForDurableAsync(
                It.IsAny<IEnumerable<string>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .Callback(() => abortedReports.Add("tracking-1"))
            .Returns(Task.CompletedTask);
        var purger = new Mock<IResourceCachePurger>();
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        producer
            .Setup(item => item.ProduceAsync(
                It.IsAny<string>(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeliveryResult<ResourceKey, ResourcesNormalizedValue>());
        var listener = BuildListener(resourceCache, producer, abort.Object, purger.Object);
        var message = BuildConsumeResult([]);
        message.Message.Value.ScheduledReports.Add(new ScheduledReport { ReportTrackingId = "tracking-2" });

        await listener.ProcessMessageAsync(message, CancellationToken.None);

        purger.Verify(
            item => item.PurgeAsync(It.IsAny<ResourcesAcquiredValue>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
        producer.Verify(
            item => item.ProduceAsync(
                KafkaTopic.ResourcesNormalized.ToString(),
                It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task SuccessStatusIsAwaitedBeforeDownstreamPublicationAndCacheCleanup()
    {
        var order = new List<string>();
        var status = new Mock<INormalizationStatusPublisher>();
        status.Setup(p => p.PublishAsync(It.IsAny<ResourceKey>(), It.IsAny<ResourcesAcquiredValue>(),
                It.IsAny<Headers>(), true, It.IsAny<long?>(), null, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("status"))
            .Returns(Task.CompletedTask);
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        producer.Setup(p => p.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<ResourceKey, ResourcesNormalizedValue>>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("downstream"))
            .ReturnsAsync(new DeliveryResult<ResourceKey, ResourcesNormalizedValue>());
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("delete"))
            .Returns(Task.CompletedTask);
        using var cts = new CancellationTokenSource();
        var result = BuildConsumeResult([]);
        await BuildListener(cache, producer, statusPublisher: status.Object).ProcessMessageAsync(result, cts.Token);
        Assert.Equal(new[] { "status", "downstream", "delete" }, order);
        status.Verify(p => p.PublishAsync(result.Message.Key, result.Message.Value, result.Message.Headers,
            true, It.Is<long?>(ms => ms >= 0), null, cts.Token), Times.Once);
    }

    [Fact]
    public async Task FailedSuccessSend_RetainsCacheAndDoesNotPublishDownstream()
    {
        var status = new Mock<INormalizationStatusPublisher>();
        status.Setup(p => p.PublishAsync(It.IsAny<ResourceKey>(), It.IsAny<ResourcesAcquiredValue>(),
                It.IsAny<Headers>(), true, It.IsAny<long?>(), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("status broker unavailable"));
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.GetResourceTypeByCacheKey(PatientCacheKey)).Returns(FhirResourceType.Patient);
        cache.Setup(c => c.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new Patient { Id = PatientId }]);
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            BuildListener(cache, producer, statusPublisher: status.Object)
                .ProcessMessageAsync(BuildConsumeResult([PatientCacheKey]), CancellationToken.None));
        producer.VerifyNoOtherCalls();
        cache.Verify(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyTerminalFailurePublishesFailureStatus(bool terminal)
    {
        var status = new Mock<INormalizationStatusPublisher>();
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.GetResourceTypeByCacheKey(PatientCacheKey)).Returns(FhirResourceType.Patient);
        if (terminal)
            cache.Setup(c => c.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        else
            cache.Setup(c => c.GetAsync(PatientCacheKey, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new TransientException("cache unavailable"));
        var result = BuildConsumeResult([PatientCacheKey]);
        await BuildListener(cache, new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>(), statusPublisher: status.Object)
            .ConsumeMessageAsync(result, CancellationToken.None);
        status.Verify(p => p.PublishAsync(result.Message.Key, result.Message.Value, result.Message.Headers,
            false, It.Is<long?>(ms => ms >= 0), It.Is<string>(s => s.Contains("contained no resources")),
            It.IsAny<CancellationToken>()), terminal ? Times.Once() : Times.Never());
        if (!terminal)
            status.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AbortedReportOrHostCancellationDoesNotPublishStatus()
    {
        var status = new Mock<INormalizationStatusPublisher>();
        var abort = new InMemoryPipelineAbortRegistry();
        await abort.AbortAsync(FacilityId, reportId: null, TimeSpan.FromDays(1));
        await BuildListener(new Mock<IResourceCache>(), new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>(),
                abort, statusPublisher: status.Object)
            .ConsumeMessageAsync(BuildConsumeResult([]), CancellationToken.None);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.GetResourceTypeByCacheKey(PatientCacheKey)).Returns(FhirResourceType.Patient);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BuildListener(cache, new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>(), statusPublisher: status.Object)
                .ConsumeMessageAsync(BuildConsumeResult([PatientCacheKey]), cts.Token));
        status.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CacheCleanupFailureAfterSuccessfulHandoffDoesNotFailNormalization()
    {
        var status = new Mock<INormalizationStatusPublisher>();
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("cache unavailable"));
        var producer = new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>();
        var result = BuildConsumeResult([]);
        await BuildListener(cache, producer, statusPublisher: status.Object).ConsumeMessageAsync(result, CancellationToken.None);
        status.Verify(p => p.PublishAsync(result.Message.Key, result.Message.Value, result.Message.Headers,
            true, It.IsAny<long?>(), null, It.IsAny<CancellationToken>()), Times.Once);
        status.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task NullCorrelationHeader_StillDeadLettersAndPurgesCache()
    {
        var statusProducer = new Mock<IProducer<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>();
        var statusPublisher = new NormalizationStatusPublisher(statusProducer.Object, TimeProvider.System,
            Mock.Of<ILogger<NormalizationStatusPublisher>>());
        var deadLetterHandler = new Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>();
        var purger = new Mock<IResourceCachePurger>();
        var result = BuildConsumeResult([PatientCacheKey]);
        result.Message.Headers.Remove(NormalizationConstants.HeaderNames.CorrelationId);
        result.Message.Headers.Add(NormalizationConstants.HeaderNames.CorrelationId, null);
        using var cts = new CancellationTokenSource();

        await BuildListener(new Mock<IResourceCache>(), new Mock<IProducer<ResourceKey, ResourcesNormalizedValue>>(),
                purger: purger.Object, statusPublisher: statusPublisher, deadLetterHandler: deadLetterHandler)
            .ConsumeMessageAsync(result, cts.Token);

        deadLetterHandler.Verify(h => h.HandleException(result,
            It.Is<DeadLetterException>(ex => ex.Message == "Failed to extract CorrelationId from message."), FacilityId), Times.Once);
        purger.Verify(p => p.PurgeAsync(result.Message.Value, It.IsAny<string>(), cts.Token), Times.Once);
        statusProducer.VerifyNoOtherCalls();
    }

    private static ResourcesAcquiredListener BuildListener(
        Mock<IResourceCache> resourceCache,
        Mock<IProducer<ResourceKey, ResourcesNormalizedValue>> producer,
        IPipelineAbortRegistry? abortRegistry = null,
        IResourceCachePurger? purger = null,
        Mock<IProducer<ResourceKey, MappingOutcomeEvaluatedValue>>? mappingOutcomeProducer = null,
        INormalizationStatusPublisher? statusPublisher = null,
        Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>? deadLetterHandler = null)
    {
        mappingOutcomeProducer ??= new Mock<IProducer<ResourceKey, MappingOutcomeEvaluatedValue>>();
        var sequenceQueries = new Mock<IOperationSequenceQueries>();
        sequenceQueries
            .Setup(item => item.Search(
                It.IsAny<OperationSequenceSearchModel>(),
                It.IsAny<bool>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<OperationSequenceModel>());

        var services = new ServiceCollection();
        services.AddSingleton(sequenceQueries.Object);
        if (abortRegistry != null)
            services.AddSingleton(abortRegistry);
        var serviceProvider = services.BuildServiceProvider();

        var scope = new Mock<IServiceScope>();
        scope.SetupGet(item => item.ServiceProvider).Returns(serviceProvider);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(item => item.CreateScope()).Returns(scope.Object);

        deadLetterHandler ??= new Mock<IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue>>();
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
            purger ?? Mock.Of<IResourceCachePurger>(),
            telemetrySettings.Object,
            mappingOutcomeProducer.Object,
            statusPublisher ?? Mock.Of<INormalizationStatusPublisher>());
    }

    private static ConsumeResult<ResourceKey, ResourcesAcquiredValue> BuildConsumeResult(List<string> cacheKeys)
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
                    QueryType = "Initial",
                    ReportableEvent = "Adhoc",
                    ScheduledReports = new List<ScheduledReport> { new() { ReportTrackingId = "tracking-1" } },
                    CacheKeys = cacheKeys
                }
            }
        };
    }
}

using Confluent.Kafka;
using Confluent.Kafka.Extensions.Diagnostics;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Normalization.Application.Models.Exceptions;
using LantanaGroup.Link.Normalization.Application.Models.Messages;
using LantanaGroup.Link.Normalization.Application.Models.Operations;
using LantanaGroup.Link.Normalization.Application.Models.Operations.Business.Query;
using LantanaGroup.Link.Normalization.Application.Operations;
using LantanaGroup.Link.Normalization.Application.Services;
using LantanaGroup.Link.Normalization.Application.Services.Operations;
using LantanaGroup.Link.Normalization.Application.Settings;
using LantanaGroup.Link.Normalization.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Json;
using System.Diagnostics;
using LantanaGroup.Link.Normalization.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Models.ResourceCache;
using Task = System.Threading.Tasks.Task;
using LantanaGroup.Link.Normalization.Domain.Managers;

namespace LantanaGroup.Link.Normalization.Listeners;

public class ResourcesAcquiredListener : KafkaListenerService<ResourceKey, ResourcesAcquiredValue>
{
    private readonly ILogger<ResourcesAcquiredListener> _logger;
    private readonly IKafkaConsumerFactory<ResourceKey, ResourcesAcquiredValue> _consumerFactory;
    private readonly IProducer<ResourceKey, ResourcesNormalizedValue> _producer;
    private readonly IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, string> _consumeExceptionHandler;
    private readonly IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue> _deadLetterExceptionHandler;
    private readonly ITransientExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue> _transientExceptionHandler;
    private readonly INormalizationServiceMetrics _metrics;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ServiceInformation _serviceInformation;

    private readonly CopyPropertyOperationService _copyPropertyOperationService;
    private readonly CodeMapOperationService _codeMapOperationService;
    private readonly HSLOCMapOperationService _hslocMapOperationService;
    private readonly ConditionalTransformOperationService _conditionalTransformOperationService;
    private readonly CopyLocationOperationService _copyLocationOperationService;
    private readonly CopyLocationAliasToTypeIterativelyOperationService _copyLocationAliasToTypeIterativelyOperationService;
    private readonly RemoveExtensionsOperationService _removeExtensionsOperationService;
    private readonly IResourceCache _resourceCache;
    private readonly IResourceCachePurger _resourceCachePurger;
    private readonly IOptionsMonitor<TelemetrySettings> _telemetrySettings;
    private readonly IProducer<ResourceKey, MappingOutcomeEvaluatedValue> _mappingOutcomeProducer;
    private readonly INormalizationStatusPublisher _statusPublisher;

    public ResourcesAcquiredListener(
        ILogger<ResourcesAcquiredListener> logger,
        ServiceInformation serviceInformation,
        IServiceScopeFactory scopeFactory,
        IKafkaConsumerFactory<ResourceKey, ResourcesAcquiredValue> consumerFactory,
        IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, string> consumeExceptionHandler,
        IDeadLetterExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue> deadLetterExceptionHandler,
        ITransientExceptionHandler<ResourcesAcquiredListener, ResourceKey, ResourcesAcquiredValue> transientExceptionHandler,
        INormalizationServiceMetrics metrics,
        IProducer<ResourceKey, ResourcesNormalizedValue> producer,
        CopyPropertyOperationService copyPropertyOperationService,
        CodeMapOperationService codeMapOperationService,
        HSLOCMapOperationService hslocMapOperationService,
        ConditionalTransformOperationService conditionalTransformOperationService,
        CopyLocationOperationService copyLocationOperationService,
        CopyLocationAliasToTypeIterativelyOperationService copyLocationAliasToTypeIterativelyOperationService,
        RemoveExtensionsOperationService removeExtensionsOperationService,
        IResourceCache resourceCache,
        IResourceCachePurger resourceCachePurger,
        IOptionsMonitor<TelemetrySettings> telemetrySettings,
        IProducer<ResourceKey, MappingOutcomeEvaluatedValue> mappingOutcomeProducer,
        INormalizationStatusPublisher statusPublisher)
        : base(logger, nameof(KafkaTopic.ResourcesAcquired))
    {
        this._logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _consumerFactory = consumerFactory ?? throw new ArgumentNullException(nameof(consumerFactory));
        _consumeExceptionHandler = consumeExceptionHandler ?? throw new ArgumentNullException(nameof(consumeExceptionHandler));

        _consumeExceptionHandler.Topic = $"{nameof(KafkaTopic.ResourcesAcquired)}-Error";
        _deadLetterExceptionHandler = deadLetterExceptionHandler ?? throw new ArgumentNullException(nameof(deadLetterExceptionHandler));

        _deadLetterExceptionHandler.Topic = $"{nameof(KafkaTopic.ResourcesAcquired)}-Error";
        _transientExceptionHandler = transientExceptionHandler;

        _transientExceptionHandler.Topic = KafkaTopic.ResourcesAcquiredRetry.GetStringValue();
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));

        _scopeFactory = scopeFactory;
        _producer = producer ?? throw new ArgumentNullException(nameof(producer));

        _serviceInformation = serviceInformation ?? throw new ArgumentNullException(nameof(serviceInformation));

        _copyPropertyOperationService = copyPropertyOperationService;
        _codeMapOperationService = codeMapOperationService ?? throw new ArgumentNullException(nameof(codeMapOperationService));
        _hslocMapOperationService = hslocMapOperationService ?? throw new ArgumentNullException(nameof(hslocMapOperationService));
        _conditionalTransformOperationService = conditionalTransformOperationService ?? throw new ArgumentNullException(nameof(conditionalTransformOperationService));
        _copyLocationOperationService = copyLocationOperationService ?? throw new ArgumentNullException(nameof(copyLocationOperationService));
        _copyLocationAliasToTypeIterativelyOperationService = copyLocationAliasToTypeIterativelyOperationService ?? throw new ArgumentNullException(nameof(copyLocationAliasToTypeIterativelyOperationService));
        _removeExtensionsOperationService = removeExtensionsOperationService ?? throw new ArgumentNullException(nameof(removeExtensionsOperationService));
        _resourceCache = resourceCache ?? throw new ArgumentNullException(nameof(resourceCache));
        _resourceCachePurger = resourceCachePurger ?? throw new ArgumentNullException(nameof(resourceCachePurger));
        _telemetrySettings = telemetrySettings ?? throw new ArgumentNullException(nameof(telemetrySettings));
        _mappingOutcomeProducer = mappingOutcomeProducer ?? throw new ArgumentNullException(nameof(mappingOutcomeProducer));
        _statusPublisher = statusPublisher ?? throw new ArgumentNullException(nameof(statusPublisher));
    }

    /// <summary>
    /// Creates the consumer for the ResourcesAcquired topic.
    /// </summary>
    protected override IConsumer<ResourceKey, ResourcesAcquiredValue> CreateConsumer()
    {
        return _consumerFactory.CreateConsumer(new ConsumerConfig
        {
            GroupId = _serviceInformation.ServiceConfigName,
            EnableAutoCommit = false
        });
    }

    /// <summary>
    /// Consumes one ResourcesAcquired event, normalizes its resources, and commits it.
    /// </summary>
    protected override async Task ConsumeOnceAsync(IConsumer<ResourceKey, ResourcesAcquiredValue> consumer,
                                                   CancellationToken cancellationToken)
    {
        await consumer.ConsumeWithInstrumentation(async (result, consumeCancellationToken) =>
        {
            try
            {
                await ConsumeMessageAsync(result, consumeCancellationToken);
            }
            finally
            {
                if (!consumeCancellationToken.IsCancellationRequested)
                    consumer.Commit(result);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Sends a record that could not be consumed to the error topic and commits its offset; the base class handles
    /// anything else.
    /// </summary>
    protected override Task HandleLoopErrorAsync(IConsumer<ResourceKey, ResourcesAcquiredValue> consumer,
                                                 Exception exception,
                                                 CancellationToken cancellationToken)
    {
        // A cancellation that isn't a shutdown is not an error here: consume again.
        if (exception is OperationCanceledException)
        {
            return Task.CompletedTask;
        }

        if (exception is not ConsumeException consumeException)
        {
            return base.HandleLoopErrorAsync(consumer, exception, cancellationToken);
        }

        string facilityId = string.Empty;
        if (consumeException.ConsumerRecord?.Message?.Key != null)
        {
            try
            {
                var key = JsonSerializer.Deserialize<ResourceKey>(consumeException.ConsumerRecord.Message.Key);
                facilityId = key?.FacilityId ?? string.Empty;
            }
            catch
            {
                // ignore
            }
        }

        _consumeExceptionHandler.HandleConsumeException(consumeException, facilityId);

        TopicPartitionOffset? offset = consumeException.ConsumerRecord?.TopicPartitionOffset;
        if (offset == null)
        {
            consumer.SafeCommit(_logger);
        }
        else
        {
            consumer.SafeCommit(new List<TopicPartitionOffset> { offset }, _logger);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Processes a single consumed message and routes any failure to the dead letter or retry topic.
    /// </summary>
    /// <remarks>
    /// Separate from the consume loop (which owns only the offset commit) so that the failure routing —
    /// in particular which failures release the resource cache — is directly testable.
    /// </remarks>
    public async Task ConsumeMessageAsync(ConsumeResult<ResourceKey, ResourcesAcquiredValue> result, CancellationToken consumeCancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await ProcessMessageAsync(result, consumeCancellationToken);
        }
        catch (DeadLetterException ex)
        {
            await _statusPublisher.PublishAsync(result.Message.Key, result.Message.Value, result.Message.Headers,
                false, stopwatch.ElapsedMilliseconds, ex.Message, consumeCancellationToken);
            _deadLetterExceptionHandler.HandleException(result, ex, result.Message.Key?.FacilityId ?? string.Empty);

            // Terminal failure: the message is on ResourcesAcquired-Error and will never be normalized,
            // so release its acquisition keys and the {correlationId} key normalization was writing.
            // The retry paths below must NOT do this — a redelivered message still needs its cache.
            await _resourceCachePurger.PurgeAsync(
                result.Message.Value,
                $"{nameof(KafkaTopic.ResourcesAcquired)} dead-lettered: {ex.Message}",
                consumeCancellationToken);
        }
        catch (TransientException ex)
        {
            _transientExceptionHandler.HandleException(result, ex, result.Message.Key?.FacilityId ?? string.Empty);
        }
        catch (OperationCanceledException) when (consumeCancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process ResourceAcquired event for facility {FacilityId}.", result?.Message.Key?.FacilityId?.SanitizeForLog());

            _transientExceptionHandler.HandleException(result, new TransientException("Normalization Exception thrown: " + ex.Message, ex), result.Message.Key?.FacilityId ?? string.Empty);
        }
    }

    public async Task ProcessMessageAsync(ConsumeResult<ResourceKey, ResourcesAcquiredValue> result, CancellationToken cancellationToken)
    {
        ValidateResourcesAcquiredEvent(result, out string correlationId);
        var stopwatch = Stopwatch.StartNew();

        using var duration = _metrics.MeasureNormalizationDuration(
        [
            new KeyValuePair<string, object?>(DiagnosticNames.FacilityId, result.Message.Key.FacilityId),
            new KeyValuePair<string, object?>(DiagnosticNames.Phase, DiagnosticNames.NormalizePhase(result.Message.Value.QueryType))
        ]);
        using var scope = _scopeFactory.CreateScope();
        var abortRegistry = scope.ServiceProvider.GetService<IPipelineAbortRegistry>();
        if (abortRegistry != null)
        {
            var facilityId = result.Message.Key.FacilityId;
            if (await abortRegistry.IsAbortedAsync(facilityId, reportId: null, cancellationToken))
            {
                _logger.LogDebug(
                    "Skipping ResourcesAcquired for aborted facility FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
                    facilityId.SanitizeForLog(),
                    correlationId.SanitizeForLog());
                await PurgeAbortedCorrelationAsync(result.Message.Value, correlationId, cancellationToken);
                return;
            }

            var remaining = new List<ScheduledReport>();
            foreach (var schedule in result.Message.Value.ScheduledReports ?? [])
            {
                if (await abortRegistry.IsAbortedAsync(facilityId, schedule.ReportTrackingId, cancellationToken))
                    continue;
                remaining.Add(schedule);
            }

            if (remaining.Count == 0)
            {
                _logger.LogDebug(
                    "Skipping ResourcesAcquired; every scheduled report is aborted FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
                    facilityId.SanitizeForLog(),
                    correlationId.SanitizeForLog());
                await PurgeAbortedCorrelationAsync(result.Message.Value, correlationId, cancellationToken);
                return;
            }

            result.Message.Value.ScheduledReports = remaining;
        }

        IResourceCache resourceCache = _resourceCache;
        var cacheKeys = result.Message.Value.CacheKeys ?? [];
        var copiedKeys = new List<string>(cacheKeys.Count);
        var appendedReferences = new HashSet<string>(StringComparer.Ordinal);

        var mappingOutcomes = new MappingOutcomeAccumulator();
        var normalizedResources = 0;
        var failedOperations = 0;

        await RestoreCorrelationEntryAsync(
            resourceCache,
            result.Message.Value.QueryType,
            correlationId,
            result.Message.Key.FacilityId,
            cancellationToken);

        await RegisterConfiguredCodeMapsAsync(
            scope, result.Message.Key.FacilityId, mappingOutcomes, cancellationToken);

        foreach (var cacheKey in cacheKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ResourceType resourceType = resourceCache.GetResourceTypeByCacheKey(cacheKey);

                var operationSequenceQueries = scope.ServiceProvider.GetRequiredService<IOperationSequenceQueries>();

                var sequences = await operationSequenceQueries.Search(new OperationSequenceSearchModel()
                {
                    FacilityId = result.Message.Key.FacilityId,
                    ResourceType = resourceType.ToString()
                }, cancellationToken: cancellationToken);

                List<DomainResource> resources = await resourceCache.GetAsync(cacheKey, cancellationToken);
                if (resources.Count == 0)
                {
                    // A purge can empty a listed key while this message is still being read. That is an
                    // aborted report, not a producer defect: failing it publishes a normalization error
                    // and dead-letters a message that was stopped on purpose. This is checked before the
                    // redelivery shortcut below. A supplemental restore can put the bare correlation key
                    // back after that purge, and the shortcut would then return with the restored
                    // resources still cached.
                    if (abortRegistry != null && await AllScheduledReportsAbortedAsync(
                            abortRegistry, result.Message.Key.FacilityId, result.Message.Value.ScheduledReports, cancellationToken))
                    {
                        _logger.LogInformation(
                            "Report aborted while normalizing FacilityId={FacilityId}, CorrelationId={CorrelationId}. Removing its cached resources.",
                            result.Message.Key.FacilityId.SanitizeForLog(),
                            correlationId.SanitizeForLog());
                        await PurgeAbortedCorrelationAsync(result.Message.Value, correlationId, cancellationToken);
                        return;
                    }

                    // Keys are released only after ResourcesNormalized is produced, and in listed order,
                    // so a redelivery after a full or partial release finds a leading run of empty keys.
                    // That is the only shape treated as already normalized: the first key empty, before
                    // this pass has copied anything, with the correlation entry populated. An empty key
                    // after a populated one cannot be a release, and checking the correlation entry
                    // then would only find what this pass just appended to it. Dead-lettering a real
                    // redelivery would purge {correlationId}, which MeasureEval has been told to read.
                    if (copiedKeys.Count == 0 && await resourceCache.HasResourcesAsync(correlationId, cancellationToken))
                    {
                        _logger.LogWarning(
                            "ResourcesAcquired for FacilityId={FacilityId}, CorrelationId={CorrelationId}, QueryType={QueryType} "
                            + "lists cache key {CacheKey} first, and it is empty while the correlation entry is populated. "
                            + "Treating the message as already normalized and acknowledging it without producing again.",
                            result.Message.Key.FacilityId.SanitizeForLog(),
                            correlationId.SanitizeForLog(),
                            result.Message.Value.QueryType.SanitizeForLog(),
                            cacheKey.SanitizeForLog());

                        await ReleaseEmptyAcquisitionKeysAsync(resourceCache,
                                                               cacheKeys,
                                                               correlationId,
                                                               cancellationToken);
                        return;
                    }

                    // Otherwise DA listed a key it never wrote (or stripped) resources into. That is a
                    // producer defect, not a not-ready race: retries cannot create data that was never
                    // cached (org-map filter, Encounter strip, etc.).
                    throw new DeadLetterException(
                        $"Resource cache key '{cacheKey.SanitizeForLog()}' was listed on ResourcesAcquired but contained no resources. " +
                        $"FacilityId={result.Message.Key.FacilityId.SanitizeForLog()}.");
                }

                normalizedResources += resources.Count;

                if (sequences == null || sequences.Count == 0)
                {
                    _logger.LogDebug("No operation sequences configured for {FacilityId}/{ResourceType}. Passing resource through without normalization.", result.Message.Key.FacilityId.SanitizeForLog(), resourceType.ToString().SanitizeForLog());
                }
                else
                {
                    var hslocMappingResults = new List<HSLOCMappingResult>();
                    sequences.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
                    foreach (var resource in resources)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        // IMPORTANT: step summary token format is consumed by Automation.UI
                        // normalization validation evidence parsing. Keep each token as:
                        //   "{Sequence}:{OperationType}:{OperationName}:{Outcome}"
                        // and keep the overall separator " | " in the final summary log.
                        var stepSummaries = new List<string>(sequences.Count);

                        foreach (var sequence in sequences)
                        {
                            var dbEntity = sequence.OperationResourceType.Operation;

                            if(dbEntity != null && dbEntity.IsDisabled)
                            {
                                _logger.LogDebug("Skipping disabled operation {OperationType} ({OperationName}) for {FacilityId}/{ResourceType}/{ResourceId}.", dbEntity.OperationType, dbEntity.Name.SanitizeForLog(), result.Message.Key.FacilityId.SanitizeForLog(), resource.TypeName.SanitizeForLog(), resource.Id.SanitizeForLog());
                                continue;
                            }

                            var operation = OperationHelper.GetOperation(dbEntity.OperationType, dbEntity.OperationJson);

                            if (operation == null)
                            {
                                throw new TransientException("Operation Data Entity found, but the operation failed to deserialize");
                            }

                            var operationResult = operation.OperationType switch
                            {
                                OperationType.CopyProperty => await _copyPropertyOperationService.ProcessOperationAsync((CopyPropertyOperation)operation, resource, cancellationToken: cancellationToken),
                                OperationType.CodeMap => await _codeMapOperationService.ProcessOperationAsync((CodeMapOperation)operation, resource, cancellationToken: cancellationToken),
                                OperationType.HSLOCMap => await _hslocMapOperationService.ProcessOperationAsync((HSLOCMapOperation)operation, resource, resources.OfType<Location>().ToList<DomainResource>(), cancellationToken),
                                OperationType.ConditionalTransform => await _conditionalTransformOperationService.ProcessOperationAsync((ConditionalTransformOperation)operation, resource, cancellationToken: cancellationToken),
                                OperationType.CopyLocation => await _copyLocationOperationService.ProcessOperationAsync((CopyLocationOperation)operation, resource, cancellationToken: cancellationToken),
                                OperationType.RemoveExtensions => await _removeExtensionsOperationService.ProcessOperationAsync((RemoveExtensionsOperation)operation, resource, cancellationToken: cancellationToken),
                                OperationType.CopyLocationAliasToTypeIteratively => await _copyLocationAliasToTypeIterativelyOperationService.ProcessOperationAsync((CopyLocationAliasToTypeIterativelyOperation)operation, resource, resources.OfType<Location>().ToList<DomainResource>(), cancellationToken),
                                _ => null
                            };

                            if (operationResult != null && operationResult.SuccessCode != OperationStatus.Failure)
                            {
                                stepSummaries.Add($"{sequence.Sequence}:{operation.OperationType}:{operation.Name}:{operationResult.SuccessCode}");
                                mappingOutcomes.Add(operationResult.CodeMapping);
                                
                                if (operationResult.SuccessCode == OperationStatus.Success)
                                {
                                    _metrics.IncrementResourceChangedCounter(
                                        BuildResourceChangedTags(result.Message.Key.FacilityId, correlationId, result.Message.Key.PatientId, resource.TypeName, operation.OperationType.ToString()),
                                        operationResult.SuccessCode == OperationStatus.Success);
                                }
                                
                                if(operation.OperationType == OperationType.HSLOCMap)
                                {
                                    _logger.LogDebug("HSLOCMap operation produced {CodeMappingCount} code mappings for {FacilityId}/{ResourceType}/{ResourceId}.", operationResult.CodeMapping?.Count ?? 0, result.Message.Key.FacilityId.SanitizeForLog(), resource.TypeName.SanitizeForLog(), resource.Id.SanitizeForLog());
                                    hslocMappingResults.AddRange(BuildHSLOCMappingResults(result.Message.Key.FacilityId, resource, operationResult));
                                }
                            }
                            else
                            {
                                stepSummaries.Add($"{sequence.Sequence}:{operation.OperationType}:{operation.Name}:Failure");
                                failedOperations++;
                                if (operation is CodeMapOperation codeMapOperation)
                                {
                                    mappingOutcomes.AddFailure(codeMapOperation); 
                                }

                                _logger.LogWarning("Normalization Operation Failed ({FacilityId}, {CorrelationId}, {OperationType}): {ErrorMessage}", result.Message.Key.FacilityId.SanitizeForLog(), correlationId.SanitizeForLog(), operation.OperationType.ToString().SanitizeForLog(), operationResult?.ErrorMessage?.SanitizeForLog() ?? "No Operation Result Error result");
                            }
                        }

                        var stepSummaryText = string.Join(" | ", stepSummaries).SanitizeForLog();
                        var reportTrackingId = result.Message.Value.ScheduledReports
                            .Select(sr => sr.ReportTrackingId)
                            .FirstOrDefault(id => !string.IsNullOrWhiteSpace(id)) ?? string.Empty;

                        _logger.LogInformation(
                            // IMPORTANT: this message shape is intentionally stable.
                            // Automation validators query Loki for this marker and parse
                            // FacilityId/ResourceType/ResourceId/Steps from the rendered line.
                            "[NormalizationExecutionSummary] FacilityId={FacilityId}, PatientId={PatientId}, CorrelationId={CorrelationId}, ReportTrackingId={ReportTrackingId}, ResourceType={ResourceType}, ResourceId={ResourceId}, Steps=[{Steps}]",
                            result.Message.Key.FacilityId.SanitizeForLog(),
                            result.Message.Key.PatientId.SanitizeForLog(),
                            correlationId.SanitizeForLog(),
                            reportTrackingId.SanitizeForLog(),
                            resource.TypeName.SanitizeForLog(),
                            resource.Id.SanitizeForLog(),
                            stepSummaryText);
                    }

                    try{
                        var facilityLocationLocalCodeMappingManager = scope.ServiceProvider.GetRequiredService<IFacilityLocationLocalCodeMappingManager>();
                        await facilityLocationLocalCodeMappingManager.UpdateFacilityLocationLocalCodeMappings(result.Message.Key.FacilityId, hslocMappingResults, cancellationToken);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception)
                    {
                        _logger.LogError(
                            exception,
                            "Failed to save HSLOC map results for FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
                            result.Message.Key.FacilityId.SanitizeForLog(),
                            correlationId.SanitizeForLog());

                        throw new TransientException("Failed to save HSLOC map results.", exception);
                    }
                }

            await resourceCache.AppendResourcesAsync(correlationId, resources, resourceType, cancellationToken);
            copiedKeys.Add(cacheKey);
            appendedReferences.UnionWith(resources.Select(resource => resource.TypeName + "/" + resource.Id));
        }

        if (cacheKeys.Count == 0)
        {
            _logger.LogInformation(
                "ResourcesAcquired listed no cache keys for FacilityId={FacilityId}, CorrelationId={CorrelationId}. Producing ResourcesNormalized so the pipeline can complete.",
                result.Message.Key.FacilityId.SanitizeForLog(),
                correlationId.SanitizeForLog());
        }

        // The durability barrier. ResourcesNormalized names this correlation's cache key, and the
        // durable write for it is still on a background queue -- produce first and a reader can
        // arrive after the cache entry is evicted but before the durable copy exists.
        //
        // Scoped to the resources this message appended. A failure is kept until its resources are
        // written again, and the redelivery that does that may land on another pod -- so a wait on
        // the whole key here would keep failing on a failure this pod still remembers, for data
        // durable storage already holds.
        await resourceCache.WaitForDurableAsync([correlationId], appendedReferences, cancellationToken);

        // The abort check at the top only covers a report aborted before this message started. A report aborted while
        // it was being normalized has its cache purged by Data Acquisition after the abort flag is written, so
        // whatever this pass appended before that purge is removed with it. What this pass appended after the purge
        // would come back, so check the flag once more now that every write is durable and delete the correlation's
        // entries here. The flag is always written before the purge, so a write that lands after the purge is
        // always followed by a check that sees it.
        if (abortRegistry != null && await AllScheduledReportsAbortedAsync(
                abortRegistry, result.Message.Key.FacilityId, result.Message.Value.ScheduledReports, cancellationToken))
        {
            _logger.LogInformation(
                "Report aborted while normalizing FacilityId={FacilityId}, CorrelationId={CorrelationId}. Removing its cached resources.",
                result.Message.Key.FacilityId.SanitizeForLog(),
                correlationId.SanitizeForLog());
            await PurgeAbortedCorrelationAsync(result.Message.Value, correlationId, cancellationToken);
            return;
        }

        stopwatch.Stop();
        // Await the status before downstream work or source-cache deletion. A failed success send
        // retries ResourcesAcquired with its original completion timestamp and source data intact.
        await _statusPublisher.PublishAsync(result.Message.Key, result.Message.Value, result.Message.Headers,
            true, stopwatch.ElapsedMilliseconds, null, cancellationToken);

        await ProduceResourcesNormalizedMessage(result, result.Message.Key.FacilityId, correlationId, cancellationToken);
        await RecordReportActivityAsync(scope, result.Message.Value, result.Message.Key.FacilityId, correlationId, normalizedResources, failedOperations, cancellationToken);

        // Deliberately after ResourcesNormalized. A ResourcesNormalized failure throws, so the whole
        // ResourcesAcquired message is redelivered and reprocessed; produced first, the outcome would
        // then be produced a second time for the same pass. Report merges by (CorrelationId, QueryType)
        // and replaces that pass, so the duplicate is harmless rather than double-counted -- but it is
        // avoidable noise on the topic, and this order also means a produce failure here can be
        // swallowed without the pipeline caring, because the pipeline's own message is already out.
        //
        // Produced even when nothing was acquired: the configured code maps are declared up front, so
        // this still reports them with zero counts, which is what separates "nothing reached the map"
        // from "no map is configured".
        await ProduceMappingOutcomeEvaluatedMessage(
            result.Message.Key.FacilityId,
            result.Message.Key.PatientId,
            correlationId,
            result.Message.Value,
            mappingOutcomes,
            cancellationToken);

        await TryReleaseAcquisitionKeysAsync(resourceCache, copiedKeys, correlationId, cancellationToken);
    }

    /// <summary>
    /// Deletes the cache keys the aborted message listed, and the bare correlation key.
    /// </summary>
    /// <remarks>
    /// <see cref="ResourceCachePurger.PurgeAsync"/> deletes nothing when <c>CacheKeys</c> is empty, which a
    /// supplemental message is allowed to be. Restoring the correlation entry can recreate
    /// <c>{correlationId}</c> after Data Acquisition has purged it, so the bare key is included here.
    /// </remarks>
    private Task PurgeAbortedCorrelationAsync(
        ResourcesAcquiredValue value,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var keys = value.CacheKeys?.Where(key => !string.IsNullOrWhiteSpace(key)).ToList() ?? [];
        if (!keys.Contains(correlationId, StringComparer.Ordinal))
        {
            keys.Add(correlationId);
        }

        return _resourceCachePurger.PurgeAsync(new ResourcesAcquiredValue
        {
            QueryType = value.QueryType,
            ReportableEvent = value.ReportableEvent,
            ScheduledReports = value.ScheduledReports,
            CacheKeys = keys
        }, "pipeline aborted", cancellationToken);
    }

    /// <summary>
    /// True when the facility, or every report the message still serves, has been aborted.
    /// </summary>
    private static async Task<bool> AllScheduledReportsAbortedAsync(
        IPipelineAbortRegistry abortRegistry,
        string facilityId,
        List<ScheduledReport>? scheduledReports,
        CancellationToken cancellationToken)
    {
        if (await abortRegistry.IsAbortedAsync(facilityId, reportId: null, cancellationToken))
        {
            return true;
        }

        if (scheduledReports == null || scheduledReports.Count == 0)
        {
            return false;
        }

        foreach (var schedule in scheduledReports)
        {
            if (!await abortRegistry.IsAbortedAsync(facilityId, schedule.ReportTrackingId, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Releases the listed keys that already read empty, when a message is taken to be a redelivery.
    /// </summary>
    /// <remarks>
    /// That conclusion is inferred from the first listed key being empty while the correlation entry is
    /// populated, and a supplemental message can match it too, because the initial pass populated the
    /// entry. Releasing every listed key would then delete that pass's resources unread. A key that still
    /// holds resources is left to expiry and the storage lifecycle rule instead, and named in a warning,
    /// so a pass skipped this way is visible. A key whose state cannot be read is treated as holding
    /// resources.
    /// </remarks>
    private async Task ReleaseEmptyAcquisitionKeysAsync(
        IResourceCache resourceCache,
        List<string> cacheKeys,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var emptyKeys = new List<string>(cacheKeys.Count);
        var populatedKeys = new List<string>();

        foreach (var cacheKey in cacheKeys)
        {
            if (await KeyHoldsResourcesAsync(resourceCache, cacheKey, cancellationToken))
            {
                populatedKeys.Add(cacheKey);
            }
            else
            {
                emptyKeys.Add(cacheKey);
            }
        }

        if (populatedKeys.Count > 0)
        {
            _logger.LogWarning(
                "ResourcesAcquired for CorrelationId={CorrelationId} was acknowledged as already normalized, but "
                + "{PopulatedCount} of its listed cache key(s) still hold resources, so they were not released. "
                + "If this was not a redelivery, those resources were not normalized. Keys: [{CacheKeys}]",
                correlationId.SanitizeForLog(),
                populatedKeys.Count,
                string.Join(", ", populatedKeys).SanitizeForLog());
        }

        if (emptyKeys.Count == 0)
        {
            return;
        }

        await TryReleaseAcquisitionKeysAsync(resourceCache, emptyKeys, correlationId, cancellationToken);
    }

    private async Task<bool> KeyHoldsResourcesAsync(
        IResourceCache resourceCache,
        string cacheKey,
        CancellationToken cancellationToken)
    {
        try
        {
            return await resourceCache.HasResourcesAsync(cacheKey, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "Could not tell whether cache key {CacheKey} holds resources; leaving it in place.",
                cacheKey.SanitizeForLog());
            return true;
        }
    }

    /// <summary>
    /// Deletes the acquisition keys once their resources are in the correlation entry, on a best-effort basis.
    /// </summary>
    /// <remarks>
    /// Runs after ResourcesNormalized has gone out, so a failure here must not fail the message. A
    /// retry would find some keys already gone, and anything that then purges the message would take
    /// {correlationId} with it -- the entry MeasureEval was just told to read. The keys expire in
    /// Redis, and the storage lifecycle rule removes the blobs. Cancellation still propagates: the
    /// offset is then not committed, and the redelivery is recognised as already normalized.
    /// </remarks>
    private async Task TryReleaseAcquisitionKeysAsync(
        IResourceCache resourceCache,
        List<string> cacheKeys,
        string correlationId,
        CancellationToken cancellationToken)
    {
        try
        {
            await resourceCache.DeleteAsync(cacheKeys, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(
                exception,
                "Could not release acquisition cache keys for CorrelationId={CorrelationId} after normalizing them. "
                + "They will be removed by expiry and the storage lifecycle rule. Keys: [{CacheKeys}]",
                correlationId.SanitizeForLog(),
                string.Join(", ", cacheKeys).SanitizeForLog());
        }
    }

    // Per-report counts for the report page. Best effort: a failed count write never holds up the pipeline.
    private async Task RecordReportActivityAsync(IServiceScope scope, ResourcesAcquiredValue value, string facilityId, string correlationId, int resources, int failures, CancellationToken cancellationToken)
    {
        try
        {
            var store = scope.ServiceProvider.GetService<LantanaGroup.Link.Normalization.Application.Services.ReportActivity.INormalizationReportActivityStore>();
            if (store is null)
                return;
            var reportIds = (value.ScheduledReports ?? []).Select(s => s.ReportTrackingId).Where(id => !string.IsNullOrWhiteSpace(id));
            await store.RecordAsync(facilityId, reportIds, correlationId, value.QueryType ?? "", resources, failures, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not record report normalization counts for FacilityId={FacilityId}, CorrelationId={CorrelationId}.", facilityId.SanitizeForLog(), correlationId.SanitizeForLog());
        }
    }

    private static List<HSLOCMappingResult> BuildHSLOCMappingResults(string facilityId, DomainResource resource, OperationResult? operationResult)
    {
        var hslocMappingResults = new List<HSLOCMappingResult>();
        if(operationResult == null || operationResult.SuccessCode == OperationStatus.Failure || resource is not Location location)
        {
            return hslocMappingResults;
        }
        var hslocMappingResult = new HSLOCMappingResult(facilityId, (Location)resource);
        foreach (var mapping in operationResult.CodeMapping ?? [])
        {
            var sourceSystem = mapping.SourceSystem ?? string.Empty;
            if (mapping.MappedCodes != null)
            {
                foreach (var mappedCode in mapping.MappedCodes)
                {
                    hslocMappingResult.LocationTypeCodes.Add(new HSLOCMappingResultCode
                    {
                        SourceSystem = sourceSystem,
                        SourceCode = mappedCode.SourceCode,
                        TargetCode = mappedCode.TargetCode
                    });
                }
            }
            if (mapping.UnmappedCodes != null)
            {
                foreach (var unmappedCode in mapping.UnmappedCodes)
                {
                    hslocMappingResult.LocationTypeCodes.Add(new HSLOCMappingResultCode
                    {
                        SourceSystem = sourceSystem,
                        SourceCode = unmappedCode,
                        TargetCode = null
                    });
                }
            }
        }
        hslocMappingResults.Add(hslocMappingResult);
        return hslocMappingResults;
    }

    private void ValidateResourcesAcquiredEvent(ConsumeResult<ResourceKey, ResourcesAcquiredValue>? message, out string correlationId)
    {
        if (message == null || message.Message == null)
        {
            throw new DeadLetterException("Event is null");
        }

        if (message.Message.Key == null || string.IsNullOrWhiteSpace(message.Message.Key.FacilityId) || string.IsNullOrWhiteSpace(message.Message.Key.PatientId))
        {
            throw new DeadLetterException("Malformed key in the event. Facility Id and Patient Id are required.");
        }

        if (string.IsNullOrWhiteSpace(message.Message.Value?.QueryType))
        {
            throw new DeadLetterException("Malformed value in the event. QueryType is required.");
        }

        if (message.Message.Value.ScheduledReports == null || message.Message.Value.ScheduledReports.Count == 0)
        {
            throw new DeadLetterException("Malformed value in the event. At least one ScheduledReport must be included.");
        }

        if (string.IsNullOrEmpty(message.Message.Value.ReportableEvent))
        {
            throw new DeadLetterException("Malformed value in the event. ReportableEvent is required.");
        }

        try
        {
            correlationId = ExtractCorrelationId(message.Message);
        }
        catch (Exception ex)
        {
            throw new DeadLetterException("Failed to extract CorrelationId from message.", ex);
        }
    }

    private List<KeyValuePair<string, object?>> BuildResourceChangedTags(
        string facilityId,
        string correlationId,
        string? patientId,
        string resourceType,
        string operationType)
    {
        var tags = new List<KeyValuePair<string, object?>>
        {
            new(DiagnosticNames.FacilityId, facilityId),
            new(DiagnosticNames.ResourceType, resourceType),
            new(DiagnosticNames.OperationType, operationType)
        };

        if (_telemetrySettings.CurrentValue.PatientTags)
        {
            tags.Add(new(DiagnosticNames.PatientId, patientId));
            tags.Add(new(DiagnosticNames.CorrelationId, correlationId));
        }

        return tags;
    }

    private async Task ProduceResourcesNormalizedMessage(ConsumeResult<ResourceKey, ResourcesAcquiredValue>? message, string facilityId, string correlationId, CancellationToken cancellationToken = default)
    {
        var headers = new Headers
        {
            new Header(NormalizationConstants.HeaderNames.CorrelationId, Encoding.UTF8.GetBytes(correlationId))
        };
        KafkaHeaderHelper.CopyMetricsMode(message?.Message?.Headers, headers);

        var resourceNormalizedMessage = new ResourcesNormalizedValue
        {
            QueryType = message.Message.Value.QueryType,
            ScheduledReports = message.Message.Value.ScheduledReports,
            ReportableEvent = message.Message.Value.ReportableEvent,
            // Constant since the cache stopped choosing between stores: every correlation is now
            // written to blob storage, so ABS is simply true. The field itself goes when LEGLINK-1279
            // removes it from the contract in both runtimes.
            CacheKey = correlationId
        };
        Message<ResourceKey, ResourcesNormalizedValue> produceMessage = new Message<ResourceKey, ResourcesNormalizedValue>
        {
            Key = message.Message.Key,
            Headers = headers,
            Value = resourceNormalizedMessage
        };

        try
        {
            await _producer.ProduceAsync(KafkaTopic.ResourcesNormalized.ToString(), produceMessage, cancellationToken);
        }
        catch (ProduceException<ResourceKey, ResourcesNormalizedValue> ex)
        {
            _logger.LogError(ex, "Failed to produce ResourceNormalized message. FacilityId: {FacilityId}, CorrelationId: {CorrelationId}, ResourceAcquired Partition: {Partition}, ResourceAcquired Offset: {Offset}", facilityId.SanitizeForLog(), correlationId.SanitizeForLog(), message.Partition.Value, message.Offset.Value);
            throw new TransientException($"Failed to produce ResourcesNormalized message: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Restores the correlation cache entry before a supplemental pass appends to it.
    /// </summary>
    /// <remarks>
    /// The two query plans are disjoint, so the record a measure is evaluated against only exists
    /// as the accumulation of both passes. The cache can evict the entry while the supplemental
    /// acquisition runs, and an append to an evicted entry recreates it holding only this pass's
    /// resources -- non-empty, so it reads as complete and shadows the durable copy that is.
    /// Reading it first repopulates it from durable storage, so the appends that follow extend the
    /// initial pass rather than replacing it. See dev-docs/resource-cache.md.
    /// </remarks>
    private async Task RestoreCorrelationEntryAsync(
        IResourceCache resourceCache,
        string queryType,
        string correlationId,
        string facilityId,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(queryType, nameof(QueryType.Supplemental), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var entryComplete = false;

        try
        {
            // Asked before reading, because the usual answer is that nothing needs restoring and the
            // read would deserialize every resource in the correlation to discover that. The check
            // compares two counts.
            entryComplete = await resourceCache.IsEntryCompleteAsync(correlationId, cancellationToken);
            if (!entryComplete)
            {
                var restored = await resourceCache.GetAsync(correlationId, cancellationToken);

                _logger.LogDebug(
                    "Restored {ResourceCount} resource(s) to the correlation cache entry before the "
                    + "supplemental append for FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
                    restored.Count,
                    facilityId.SanitizeForLog(),
                    correlationId.SanitizeForLog());
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Best effort, and deliberately not fatal: durable storage still holds both passes, so
            // the worst case is the entry staying partial until something reads through it.
            _logger.LogWarning(
                exception,
                "Could not restore the correlation cache entry before the supplemental append for "
                + "FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
                facilityId.SanitizeForLog(),
                correlationId.SanitizeForLog());
        }

        if (entryComplete)
        {
            await PersistUncountedEntryAsync(resourceCache, correlationId, facilityId, cancellationToken);
        }
    }

    /// <summary>
    /// Makes durable storage hold the whole correlation entry before a supplemental pass appends to it,
    /// when the cached entry carries no durable count.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reads trust a cached entry with no count as whole, which assumes durable storage holds the same.
    /// An entry the previous release wrote went to one store only, usually the cache, so durable storage
    /// may hold none of the initial pass. The supplemental append would then leave it holding only this
    /// pass, and that is all a read finds once the cache evicts the entry.
    /// </para>
    /// <para>
    /// Appending the cached entry is a merge, so it cannot remove anything a durable copy already holds,
    /// and it lands before this pass's appends because writes to one key are serialized. Unlike the
    /// restore above, a failure is raised: carrying on would leave the durable copy short.
    /// </para>
    /// </remarks>
    private async Task PersistUncountedEntryAsync(
        IResourceCache resourceCache,
        string correlationId,
        string facilityId,
        CancellationToken cancellationToken)
    {
        var durableCount = await resourceCache.GetDurableResourceCountAsync(correlationId, cancellationToken);
        if (durableCount.Status != DurableCountStatus.NotRecorded)
        {
            return;
        }

        var cached = await resourceCache.GetAsync(correlationId, cancellationToken);
        if (cached.Count == 0)
        {
            return;
        }

        // Neither store reads the type for a correlation entry: each resource is keyed by its own.
        await resourceCache.AppendResourcesAsync(correlationId, cached, ResourceType.Bundle, cancellationToken);
        await resourceCache.WaitForDurableAsync([correlationId], cancellationToken);

        _logger.LogInformation(
            "Wrote {ResourceCount} cached resource(s) with no durable count to durable storage before the "
            + "supplemental append for FacilityId={FacilityId}, CorrelationId={CorrelationId}.",
            cached.Count,
            facilityId.SanitizeForLog(),
            correlationId.SanitizeForLog());
    }

    /// <summary>
    /// Declares every code map the facility has configured, before any resource is looked at.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The loop below only visits resource types Data Acquisition actually acquired -- a type it fetched
    /// nothing for has no cache key, so its operation sequences are never even read. That leaves a facility
    /// with a configured code map and no matching resource indistinguishable from one with no code map at
    /// all: both report an empty outcome list. Declaring the configured maps up front separates them, since
    /// a map nothing exercised then reports zero counts instead of being absent.
    /// </para>
    /// <para>
    /// Searched across every resource type rather than per type, for the same reason. Results are cached
    /// per facility by <c>OperationSequenceQueries</c>. The cache key includes a database revision that
    /// configuration writes increment, so an unchanged facility is still one sequence lookup per
    /// patient-correlation, not one per resource.
    /// </para>
    /// </remarks>
    private async Task RegisterConfiguredCodeMapsAsync(
        IServiceScope scope,
        string facilityId,
        MappingOutcomeAccumulator mappingOutcomes,
        CancellationToken cancellationToken)
    {
        try
        {
            var operationSequenceQueries = scope.ServiceProvider.GetRequiredService<IOperationSequenceQueries>();

            var sequences = await operationSequenceQueries.Search(
                new OperationSequenceSearchModel { FacilityId = facilityId },
                cancellationToken: cancellationToken);

            foreach (var sequence in sequences ?? [])
            {
                var dbEntity = sequence.OperationResourceType?.Operation;

                if (dbEntity is null || dbEntity.IsDisabled ||
                    (dbEntity.OperationType != OperationType.CodeMap.ToString() && dbEntity.OperationType != OperationType.HSLOCMap.ToString()))
                {
                    continue;
                }

                if (OperationHelper.GetOperation(dbEntity.OperationType, dbEntity.OperationJson) is CodeMapOperation codeMapOperation)
                {
                    mappingOutcomes.Register(codeMapOperation);
                }
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Declaring the configured maps only sharpens the reported status; it is not the normalization
            // work itself. Failing the message here would stop a patient's resources from being normalized
            // over a reporting detail, so the run continues with the less precise result.
            //
            // Cancellation is excluded deliberately. The Search above takes the ambient token, so on
            // shutdown this would otherwise absorb the OperationCanceledException and let the whole
            // resource loop and both produces run on a cancelled token instead of unwinding.
            _logger.LogWarning(
                exception,
                "Could not read the configured code maps for {FacilityId}; a code map that never runs will report as unconfigured.",
                facilityId.SanitizeForLog());
        }
    }

    private async Task ProduceMappingOutcomeEvaluatedMessage(
        string? facilityId,
        string? patientId,
        string? correlationId,
        ResourcesAcquiredValue acquiredValue,
        MappingOutcomeAccumulator mappingOutcomes,
        CancellationToken cancellationToken = default)
    {
        var outcomes = mappingOutcomes.BuildAll().ToList();
        var value = new MappingOutcomeEvaluatedValue
        {
            Source = MappingOutcomeSource.Normalization,
            ScheduledReports = acquiredValue.ScheduledReports,
            CodeMapOutcomes = outcomes,

            // Names the pass rather than the message, so a redelivery carries the same identity and the
            // consumer replaces that pass's contribution instead of adding it a second time.
            CorrelationId = correlationId,
            QueryType = acquiredValue.QueryType
        };
        var headers = new Headers
        {
            new Header(NormalizationConstants.HeaderNames.CorrelationId, Encoding.UTF8.GetBytes(correlationId ?? ""))
        };

        if (outcomes.Count != 0)
        {
            _logger.LogDebug(
                "Mapping outcomes for {FacilityId}/{CorrelationId}: {Outcomes}",
                facilityId.SanitizeForLog(),
                correlationId.SanitizeForLog(),
                string.Join(", ", outcomes.Select(o => $"{o.TargetSystem}={o.Status}")).SanitizeForLog());
        }

        try
        {
            await _mappingOutcomeProducer.ProduceAsync(KafkaTopic.MappingOutcomeEvaluated.ToString(),
                new Message<ResourceKey, MappingOutcomeEvaluatedValue>
                {
                    Key = new ResourceKey
                    {
                        FacilityId = facilityId ?? string.Empty,
                        PatientId = patientId ?? string.Empty
                    },
                    Headers = headers,
                    Value = value
                }, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogError(e, "Failed to produce MappingOutcomeEvaluated message. " +
                                "FacilityId: {FacilityId}, PatientId: {PatientId}, CorrelationId: {CorrelationId}",
                facilityId.SanitizeForLog(), 
                patientId.SanitizeForLog(),
                correlationId.SanitizeForLog());
        }
    }

    private string ExtractCorrelationId(Message<ResourceKey, ResourcesAcquiredValue> message)
    {
        var cIBytes = message.Headers.FirstOrDefault(x => x.Key == NormalizationConstants.HeaderNames.CorrelationId)?.GetValueBytes();

        if (cIBytes == null || cIBytes.Length == 0)
            throw new MissingCorrelationIdException();

        var correlationId = Encoding.UTF8.GetString(cIBytes);

        return correlationId;
    }
}

using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using DataAcquisition.Domain.Application.Models;
using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Factory;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Kafka;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi.Commands;
using LantanaGroup.Link.DataAcquisition.Domain.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Settings;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using DateTime = System.DateTime;
using QueryPhase = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.QueryPhase;
using ResourceType = Hl7.Fhir.Model.ResourceType;
using Task = System.Threading.Tasks.Task;
using LantanaGroup.Link.Shared.Application.Interfaces;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi;

public interface IFhirApiService
{
    Task<IReadOnlyCollection<string>> ExecuteRead(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, ResourceType resourceType, FhirQueryConfigurationModel fhirQueryConfiguration, DiscoveredReferenceAccumulator? referenceAccumulator = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyCollection<string>> ExecuteSearch(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, FhirQueryConfigurationModel fhirQueryConfiguration, ResourceType resourceType, DiscoveredReferenceAccumulator? referenceAccumulator = null, CancellationToken cancellationToken = default);
}

public class FhirApiService : IFhirApiService
{
    private static readonly JsonSerializerOptions _options = LinkFhirSerializerOptions.ForFhirLenientSerialization;

    private readonly IReferenceResourcesManager _referenceResourceManager;
    private readonly IReferenceResourcesQueries _referenceResourcesQueries;
    private readonly IReadFhirCommand _readFhirCommand;
    private readonly ISearchFhirCommand _searchFhirCommand;
    private readonly ILogger<FhirApiService> _logger;
    private readonly IResourceCache _resourceCache;
    private readonly ILocationMappingService _locationMappingService;
    private readonly IAuthenticationRetrievalService? _authenticationRetrievalService;
    private readonly int _searchPageSize;
    private readonly int _maxQueryStringLength;

    public FhirApiService(
        IReferenceResourcesManager referenceResourceManager,
        IReferenceResourcesQueries referenceResourcesQueries,
        ISearchFhirCommand searchFhirCommand,
        IReadFhirCommand readFhirCommand,
        ILogger<FhirApiService> logger,
        IResourceCache resourceCache,
        ILocationMappingService locationMappingService,
        IOptions<FhirSearchSettings>? fhirSearchSettings = null,
        IAuthenticationRetrievalService? authenticationRetrievalService = null)
    {
        _authenticationRetrievalService = authenticationRetrievalService;
        _referenceResourceManager = referenceResourceManager;
        _referenceResourcesQueries = referenceResourcesQueries;
        _searchFhirCommand = searchFhirCommand;
        _readFhirCommand = readFhirCommand;
        _logger = logger;
        _resourceCache = resourceCache;
        _locationMappingService = locationMappingService;
        _searchPageSize = fhirSearchSettings?.Value.ResolvePageSize() ?? FhirSearchSettings.DefaultPageSize;
        _maxQueryStringLength = fhirSearchSettings?.Value.ResolveMaxQueryStringLength() ??
                                FhirSearchSettings.DefaultMaxQueryStringLength;
    }

    #region Interface Implementation
    public async Task<IReadOnlyCollection<string>> ExecuteRead(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, ResourceType resourceType, FhirQueryConfigurationModel fhirQueryConfiguration, DiscoveredReferenceAccumulator? referenceAccumulator = null, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("FhirApiService.ExecuteRead");
        activity?.SetTag(DiagnosticNames.FacilityId, log.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, log.CorrelationId);
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, log.Id);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, log.ReportTrackingId);
        activity?.SetTag(DiagnosticNames.ResourceType, resourceType.ToString());

        var resourceIds = new List<string>();
        var resourceIdsToAcquire =
            fhirQuery.IsReference.GetValueOrDefault()
            ? fhirQuery.IdQueryParameterValues.ToList()
            : [resourceType == ResourceType.Patient ? log.PatientId.SplitReference() : log.ResourceId];
        foreach (string resourceIdToAcquire in resourceIdsToAcquire)
        {
            var ids = await ExecuteRead(log, fhirQuery, resourceType, resourceIdToAcquire, fhirQueryConfiguration, referenceAccumulator, cancellationToken);
            resourceIds.AddRange(ids);
        }
        return resourceIds;
    }

    private async Task<IReadOnlyCollection<string>> ExecuteRead(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, ResourceType resourceType, string resourceIdToAcquire, FhirQueryConfigurationModel fhirQueryConfiguration, DiscoveredReferenceAccumulator? referenceAccumulator, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("FhirApiService.ExecuteReadInternal");
        activity?.SetTag(DiagnosticNames.FacilityId, log.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, log.CorrelationId);
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, log.Id);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, log.ReportTrackingId);
        activity?.SetTag(DiagnosticNames.ResourceType, resourceType.ToString());
        activity?.SetTag(DiagnosticNames.ResourceId, resourceIdToAcquire);

        var resourceIds = new List<string>();
        var requestStartedUtc = DateTimeOffset.UtcNow;

        try
        {
            var resource = await _readFhirCommand.ExecuteAsync(
                                            new ReadFhirCommandRequest(
                                                log.FacilityId,
                                                resourceType,
                                                resourceIdToAcquire,
                                                fhirQueryConfiguration.FhirServerBaseUrl,
                                                fhirQueryConfiguration,
                                                log.ReportTrackingId),
                                            cancellationToken);

            var filteredResources = await _locationMappingService.FilterResourcesByEncounterMappingAsync(
                log.FacilityId,
                [resource],
                cancellationToken);

            if (filteredResources.Count == 0)
            {
                string filterNote = $"[{DateTime.UtcNow}] Filtered out {resourceType}/{resource.Id} because it is not associated with the reporting organization.";
                addNoteToLog(log, filterNote);
                return resourceIds;
            }

            resourceIds.Add($"{resourceType}/{resource.Id}");

            InsertDateExtension(resource);

            // Reference discovery: accumulate discovered ref ids into the per-execution
            // accumulator. Drained once at the end of the primary log's execution by
            // ReferenceResourceService.FetchAndPersistAsync, which creates a single
            // batched reference-fetch DataAcquisitionLog per (correlation, type) for
            // cache misses (executed inline, retried by the AcquisitionProcessingJob on
            // failure) and a separate audit-only Completed log for cache hits.
            if (referenceAccumulator != null)
            {
                var validResourceTypes = fhirQuery.ResourceReferenceTypes
                    .Select(x => x.ResourceType)
                    .Where(resourceReferenceType => !string.IsNullOrWhiteSpace(resourceReferenceType))
                    .Select(resourceReferenceType => resourceReferenceType!)
                    .ToList();

                var refResources = ReferenceResourceBundleExtractor.Extract(resource, validResourceTypes);
                if(refResources.Count > 0)
                {
                    addNoteToLog(log, $"[{DateTime.UtcNow}] Discovered {refResources.Count} reference(s) in read resource.");
                }
                AccumulateDiscoveredReferences(refResources, referenceAccumulator);
            }

            await UpdateResourceMappingsAsync(log, [resource], cancellationToken);

            await AddResourcesToCacheAsync(log, [resource], cancellationToken);

            return resourceIds;
        }
        catch (TooManyRequestsException ex)
        {
            throw; // Propagate to higher level
        }
        catch (FhirOperationException ex)
        {
            if (fhirQuery.IsReference.GetValueOrDefault() && (ex.Status == HttpStatusCode.NotFound || ex.Status == HttpStatusCode.Gone))
            {
                return resourceIds;
            }

            if (ex.Status == HttpStatusCode.Unauthorized)
            {
                await InvalidateAuthenticationAsync(log, fhirQueryConfiguration, requestStartedUtc, cancellationToken);
            }

            string note = $"[{DateTime.UtcNow}] HTTP {ex.Status} returned for Read operation. See application logs for details.";

            addNoteToLog(log, note);
            _logger.LogError(ex,
                             "FhirOperationException for log {LogId} with facility {FacilityId}: {note}",
                             log.Id.SanitizeForLog(),
                             log.FacilityId.SanitizeForLog(),
                             note.SanitizeForLog());
            throw new OpOutcomeException(note, ex);
        }
    }

    public async Task<IReadOnlyCollection<string>> ExecuteSearch(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, FhirQueryConfigurationModel fhirQueryConfiguration, ResourceType resourceType, DiscoveredReferenceAccumulator? referenceAccumulator = null, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("FhirApiService.ExecuteSearch");
        activity?.SetTag(DiagnosticNames.FacilityId, log.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, log.CorrelationId);
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, log.Id);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, log.ReportTrackingId);
        activity?.SetTag(DiagnosticNames.ResourceType, resourceType.ToString());

        if (log == null) throw new ArgumentNullException(nameof(log));
        if (fhirQuery == null) throw new ArgumentNullException(nameof(fhirQuery));
        if (fhirQueryConfiguration == null) throw new ArgumentNullException(nameof(fhirQueryConfiguration));

        var resourceIds = new List<string>();

        if (fhirQuery.IsReference.GetValueOrDefault())
        {
            int batchSize = fhirQuery.Paged.GetValueOrDefault();
            if (batchSize <= 0)
            {
                batchSize = int.MaxValue;
            }
            var resourceIdsToAcquire = fhirQuery.IdQueryParameterValues.ToList();
            var queryLengthLimit = QueryStringLengthLimit(fhirQuery);
            var maxIdsLength = queryLengthLimit == int.MaxValue
                ? int.MaxValue
                : queryLengthLimit - "_id=".Length;
            var idBatches = FhirSearchLimits.ChunkByEncodedLength(resourceIdsToAcquire, batchSize, maxIdsLength);
            WarnWhenSplitForLength(log,
                                   resourceType,
                                   idBatches.Count,
                                   resourceIdsToAcquire.Chunk(batchSize).Count());
            foreach (var batchIds in idBatches)
            {
                var searchParams = BuildSearchParams([$"_id={string.Join(',', batchIds)}"]);
                var ids = await ExecutePagingSearch(log, fhirQuery, searchParams, fhirQueryConfiguration, resourceType, referenceAccumulator, cancellationToken);
                resourceIds.AddRange(ids);
            }
            return resourceIds;
        }
        else
        {
            var queryLengthLimit = QueryStringLengthLimit(fhirQuery);
            var parameterBatches = FhirSearchLimits.SplitOversizedIdParameters(
                fhirQuery.QueryParameters,
                FhirSearchLimits.MaxIdsPerParameter,
                queryLengthLimit == int.MaxValue ? 0 : queryLengthLimit);
            var countOnlyBatches = FhirSearchLimits.SplitOversizedIdParameters(fhirQuery.QueryParameters,
                                                                               FhirSearchLimits.MaxIdsPerParameter);
            WarnWhenSplitForLength(log, resourceType, parameterBatches.Count, countOnlyBatches.Count);
            foreach (var batch in parameterBatches)
            {
                var searchParams = BuildSearchParams(batch);
                var ids = await ExecutePagingSearch(log, fhirQuery, searchParams, fhirQueryConfiguration, resourceType, referenceAccumulator, cancellationToken);
                if (ids != null)
                    resourceIds.AddRange(ids);
            }

            return resourceIds;
        }
    }
    #endregion

    #region Private Methods
    private async Task<List<string>> ExecutePagingSearch(DataAcquisitionLogModel log, FhirQueryModel fhirQuery, SearchParams searchParams, FhirQueryConfigurationModel fhirQueryConfiguration, ResourceType resourceType, DiscoveredReferenceAccumulator? referenceAccumulator, CancellationToken cancellationToken = default)
    {
        using var activity = ServiceActivitySource.Instance.StartActivity("FhirApiService.ExecutePagingSearch");
        activity?.SetTag(DiagnosticNames.FacilityId, log.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, log.CorrelationId);
        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, log.Id);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, log.ReportTrackingId);
        activity?.SetTag(DiagnosticNames.ResourceType, resourceType.ToString());

        var isReferenceLog = fhirQuery.IsReference.GetValueOrDefault();
        var resourceIds = new List<string>();
        ApplySearchPageSize(searchParams, fhirQuery);
        var pageNumber = 0;
        _logger.LogInformation(
            "Log {LogId} retrieving paged results: starting {ResourceType} search facility={FacilityId} correlationId={CorrelationId} report={ReportTrackingId}",
            log.Id.SanitizeForLog(),
            resourceType.SanitizeForLog(),
            log.FacilityId.SanitizeForLog(),
            log.CorrelationId.SanitizeForLog(),
            log.ReportTrackingId.SanitizeForLog());
        var requestStartedUtc = DateTimeOffset.UtcNow;
        try
        {
            await foreach (var bundle in _searchFhirCommand.ExecuteAsync(
                            new SearchFhirCommandRequest(
                                fhirQueryConfiguration,
                            resourceType,
                            searchParams,
                            log.FacilityId,
                            log.PatientId,
                            log.CorrelationId,
                            log.QueryPhase,
                            fhirQuery.QueryType,
                            log.ReportTrackingId),
                            cancellationToken))
            {
                var resources = bundle.Entry
                    .Where(e => e.Resource != null && e.Resource.TypeName != "OperationOutcome")
                    .Select(e => e.Resource)
                    .ToList();

                var outcomes = bundle.Entry
                    .Where(e => e.Resource is OperationOutcome)
                    .Select(e => (OperationOutcome)e.Resource)
                    .ToList();

                if (outcomes.Any())
                {
                    string searchOutcomeNote = $"[{DateTime.UtcNow}] OperationOutcome(s) found in search bundle. See application logs for details.";
                    addNoteToLog(log, searchOutcomeNote);
                    foreach (var outcome in outcomes)
                    {
                        string outcomeDetail = JsonSerializer.Serialize(outcome, _options);
                        _logger.LogInformation("OperationOutcome found in successful search bundle for log {LogId}: {outcomeDetail}", log.Id, outcomeDetail);
                    }
                }

                var originalCount = resources.Count;
                resources = await _locationMappingService.FilterResourcesByEncounterMappingAsync(
                    log.FacilityId,
                    resources,
                    cancellationToken);
                var filteredCount = resources.Count;
                if (originalCount != filteredCount)
                {
                    string filterNote = $"[{DateTime.UtcNow}] Filtered out {originalCount - filteredCount} of {originalCount} resource(s) because they are not associated with the reporting organization.";
                    addNoteToLog(log, filterNote);
                }

                // Reference discovery: collect ref ids from filtered resources into the per-
                // execution accumulator. Drained at end of primary log execution by
                // ReferenceResourceService.FetchAndPersistAsync.
                if (referenceAccumulator != null)
                {
                    var validResourceTypes = fhirQuery.ResourceReferenceTypes
                        .Select(x => x.ResourceType)
                        .Where(resourceReferenceType => !string.IsNullOrWhiteSpace(resourceReferenceType))
                        .Select(resourceReferenceType => resourceReferenceType!)
                        .ToList();

                    var refResources = resources
                        .SelectMany(resource => ReferenceResourceBundleExtractor.Extract(resource, validResourceTypes))
                        .ToList();
                    if(refResources.Count > 0)
                    {
                        addNoteToLog(log, $"[{DateTime.UtcNow}] Discovered {refResources.Count} reference(s) in search bundle.");
                    }
                    AccumulateDiscoveredReferences(refResources, referenceAccumulator);
                }

                resourceIds.AddRange(resources.Select(r => $"{r.TypeName}/{r.Id}"));

                // When this is a reference-phase log, persist each fetched resource into
                // the canonical ReferenceResources cache (upsert) and junction it to the
                // log so subsequent correlations can cache-hit without a FHIR round trip.
                if (isReferenceLog && resources.Count > 0)
                {
                    await PersistAcquiredReferenceResourcesAsync(log, resources, cancellationToken);
                }

                foreach (var resource in resources)
                {
                    InsertDateExtension((DomainResource)resource);
                }

                await UpdateResourceMappingsAsync(log, resources, cancellationToken);

                await AddResourcesToCacheAsync(log, resources, cancellationToken);

                pageNumber++;
                var hasNextPage = bundle.Link?.Exists(link => link.Relation == "next") == true;
                var resourceLabel = resources.Count == 1 ? "resource" : "resources";
                _logger.LogInformation(
                    "Log {LogId} retrieving paged results: {ResourceType} page {PageNumber} ({PageResourceCount} {ResourceLabel} this page, {CumulativeCount} total so far, {PagingStatus}) facility={FacilityId} correlationId={CorrelationId} report={ReportTrackingId}",
                    log.Id.SanitizeForLog(),
                    resourceType.SanitizeForLog(),
                    pageNumber,
                    resources.Count,
                    resourceLabel,
                    resourceIds.Count,
                    hasNextPage ? "fetching next page" : "last page",
                    log.FacilityId.SanitizeForLog(),
                    log.CorrelationId.SanitizeForLog(),
                    log.ReportTrackingId.SanitizeForLog());

                // The next page can use a token minted since the search began, and a 401 must be able to discard it.
                requestStartedUtc = DateTimeOffset.UtcNow;
            }

            return resourceIds;
        }
        catch (TooManyRequestsException ex)
        {
            throw; // Propagate to higher level
        }
        catch (FhirOperationException ex)
        {
            if (ex.Status == HttpStatusCode.Unauthorized)
            {
                await InvalidateAuthenticationAsync(log, fhirQueryConfiguration, requestStartedUtc, cancellationToken);
            }

            string note = $"[{DateTime.UtcNow}] HTTP {ex.Status} returned for Search operation. See application logs for details.";
            addNoteToLog(log, note);
            _logger.LogWarning(ex,
                               "Expected FHIR error encountered for search for log {LogId} with facility {FacilityId}: {note}",
                               log.Id.SanitizeForLog(),
                               log.FacilityId.SanitizeForLog(),
                               note.SanitizeForLog());
            throw new OpOutcomeException(note, ex, isSearch: true);
        }
    }

    /// <summary>
    /// The longest query string the search parameters of <paramref name="fhirQuery"/> may use, after room for
    /// the <c>_count</c> parameter that <see cref="ApplySearchPageSize"/> adds. A POST search sends its
    /// parameters in the body, so it has no limit (<see cref="int.MaxValue"/>).
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private int QueryStringLengthLimit(FhirQueryModel fhirQuery)
    {
        if (fhirQuery.QueryType == FhirQueryType.SearchPost)
        {
            return int.MaxValue;
        }

        var hasCount = fhirQuery.QueryParameters?.Any(parameter =>
            parameter.StartsWith("_count=", StringComparison.OrdinalIgnoreCase)) == true;
        if (hasCount)
        {
            return _maxQueryStringLength;
        }

        // At least 1, because the splitter reads a limit below 1 as no limit.
        var pageSize = fhirQuery.Paged is > 0 ? fhirQuery.Paged.Value : _searchPageSize;
        return Math.Max(1, _maxQueryStringLength - $"&_count={pageSize}".Length);
    }

    /// <summary>
    /// Adds a note to <paramref name="log"/> and logs a warning when the URL length limit made a GET search use more
    /// requests than its count limit alone. The query works, but it belongs on SearchPost.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private void WarnWhenSplitForLength(DataAcquisitionLogModel log,
                                        ResourceType resourceType,
                                        int requestCount,
                                        int countOnlyRequestCount)
    {
        if (requestCount <= countOnlyRequestCount)
        {
            return;
        }

        addNoteToLog(log,
                     $"[{DateTime.UtcNow}] The {resourceType} GET search was split into {requestCount} requests, " +
                     $"because its ids did not fit in a query string of {_maxQueryStringLength} characters. " +
                     "Use SearchPost for this query in the query plan.");
        _logger.LogWarning(
            "Log {LogId}: the {ResourceType} GET search was split into {RequestCount} requests to stay under the " +
            "query string limit of {MaxQueryStringLength} characters. Use SearchPost for this query. " +
            "facility={FacilityId} correlationId={CorrelationId}",
            log.Id.SanitizeForLog(),
            resourceType.SanitizeForLog(),
            requestCount,
            _maxQueryStringLength,
            log.FacilityId.SanitizeForLog(),
            log.CorrelationId.SanitizeForLog());
    }

    private async Task UpdateResourceMappingsAsync(
        DataAcquisitionLogModel log,
        IReadOnlyCollection<Resource> resources,
        CancellationToken cancellationToken)
    {
        var mappingResults = await _locationMappingService.UpdateResourceMappingsAsync(
            log.FacilityId,
            resources,
            cancellationToken);

        foreach (var mappingResult in mappingResults)
        {
            addNoteToLog(log,
                $"[{DateTime.UtcNow}] Location mapping updated for Location/{mappingResult.LocationId}. Part of reporting organization: {mappingResult.IsOrgLocation}");
        }
    }

    private async Task PersistAcquiredReferenceResourcesAsync(
        DataAcquisitionLogModel log,
        IReadOnlyList<Resource> resources,
        CancellationToken cancellationToken)
    {
        var toCreate = new List<CreateReferenceResourcesModel>(resources.Count);
        foreach (var resource in resources)
        {
            if (resource == null || string.IsNullOrWhiteSpace(resource.Id) || string.IsNullOrWhiteSpace(resource.TypeName))
                continue;

            string serialized;
            try
            {
                serialized = JsonSerializer.Serialize(resource, _options);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "PersistAcquiredReferenceResourcesAsync: failed to serialize {ResourceType}/{ResourceId} for log {LogId}; skipping cache persist.",
                    resource.TypeName, resource.Id, log.Id);
                continue;
            }

            toCreate.Add(new CreateReferenceResourcesModel
            {
                FacilityId = log.FacilityId,
                ResourceId = resource.Id,
                ResourceType = resource.TypeName,
                ReferenceResource = serialized,
                QueryPhase = log.QueryPhase ?? QueryPhase.Initial,
            });
        }

        if (toCreate.Count == 0)
            return;

        // Upsert canonical cache rows; do not link back into this reference log's
        // junction (the junction is reserved for primary logs that depend on them).
        await _referenceResourceManager.CreateBatchAsync(toCreate, cancellationToken);
    }

    private SearchParams BuildSearchParams(List<string> parameters)
    {
        var searchParams = new SearchParams();
        foreach (var param in parameters)
        {
            var splitParams = param.Split('=');
            if (splitParams.Length != 2)
            {
                throw new ArgumentException($"Invalid search parameter format: {param}");
            }
            searchParams.Add(splitParams[0], splitParams[1]);
        }
        return searchParams;
    }

    private void ApplySearchPageSize(SearchParams searchParams, FhirQueryModel fhirQuery)
    {
        if (searchParams.Count is > 0)
            return;

        if (fhirQuery.QueryParameters.Any(parameter =>
                parameter.StartsWith("_count=", StringComparison.OrdinalIgnoreCase)))
            return;

        // Query-plan Paged, when set, is a per-query override. Otherwise use app config
        // (FhirSearch:PageSize), which defaults to 100.
        var pageSize = fhirQuery.Paged is > 0 ? fhirQuery.Paged.Value : _searchPageSize;
        searchParams.Count = pageSize;
    }

    private async Task AddResourcesToCacheAsync(
        DataAcquisitionLogModel log,
        IReadOnlyCollection<Resource> resources,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(log.CorrelationId) || resources.Count == 0)
            return;

        var resourcesByType = new Dictionary<ResourceType, List<DomainResource>>();
        foreach (var resource in resources)
        {
            if (resource is DomainResource domainResource
                && !string.IsNullOrWhiteSpace(resource.TypeName)
                && Enum.TryParse<ResourceType>(resource.TypeName, out var resourceType))
            {
                if (!resourcesByType.TryGetValue(resourceType, out var typedResources))
                {
                    typedResources = [];
                    resourcesByType[resourceType] = typedResources;
                }

                typedResources.Add(domainResource);
            }
        }

        foreach (var (resourceType, typedResources) in resourcesByType)
        {
            await _resourceCache.AppendResourcesAsync(
                $"{log.CorrelationId}:{resourceType}",
                typedResources,
                resourceType,
                cancellationToken);

            AddAcquiredIdsToLog(log, typedResources);
        }
    }

    private void InsertDateExtension(DomainResource resource)
    {
        if (resource == null)
            throw new ArgumentNullException(nameof(resource));

        resource.Meta ??= new Meta();
        resource.Meta.Extension ??= new List<Extension>();

        if (!resource.Meta.Extension.Any(e => e.Url == DataAcquisitionConstants.Extension.DateReceivedExtensionUri))
        {
            resource.Meta.Extension.Add(new Extension
            {
                Url = DataAcquisitionConstants.Extension.DateReceivedExtensionUri,
                Value = new FhirDateTime(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"))
            });
        }
    }

    /// <summary>
    /// Adds parseable <c>Type/Id</c> references from the discovered ResourceReferences into
    /// the per-execution accumulator. Invalid / unparseable references are silently skipped
    /// — the bundle extractor is the gatekeeper for which reference types are eligible.
    /// </summary>
    private static void AccumulateDiscoveredReferences(
        IReadOnlyList<ResourceReference> refResources,
        DiscoveredReferenceAccumulator accumulator)
    {
        if (refResources == null || refResources.Count == 0)
            return;

        foreach (var rr in refResources)
        {
            if (string.IsNullOrWhiteSpace(rr?.Reference))
                continue;

            var identity = new ResourceIdentity(rr.Reference);
            if (string.IsNullOrWhiteSpace(identity.ResourceType) || string.IsNullOrWhiteSpace(identity.Id))
                continue;

            accumulator.Add(identity.ResourceType, identity.Id);
        }
    }

    /// <summary>
    /// Records resources that are in the cache on <paramref name="log"/>, so that they are handed over even when a
    /// later type, page or batch fails for good. See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private static void AddAcquiredIdsToLog(DataAcquisitionLogModel log, IReadOnlyCollection<Resource> resources)
    {
        log.ResourceAcquiredIds ??= new List<string>();
        log.ResourceAcquiredIds.AddRange(resources.Select(resource => $"{resource.TypeName}/{resource.Id}"));
    }

    private void addNoteToLog(DataAcquisitionLogModel log, string note)
    {
        if (log.Notes == null)
        {
            log.Notes = new List<string>();
        }
        log.Notes.Add(note);
    }
    #endregion

    /// <summary>
    /// Drops the facility's cached credential after a 401 so the retry authenticates afresh, unless it was obtained
    /// after <paramref name="requestStartedUtc"/>.
    /// </summary>
    private async Task InvalidateAuthenticationAsync(DataAcquisitionLogModel log,
                                                    FhirQueryConfigurationModel fhirQueryConfiguration,
                                                    DateTimeOffset requestStartedUtc,
                                                    CancellationToken cancellationToken)
    {
        if (fhirQueryConfiguration.Authentication is null)
        {
            return;
        }

        var auth = _authenticationRetrievalService?.GetAuthenticationService(fhirQueryConfiguration.Authentication);
        if (auth is null)
        {
            return;
        }

        try
        {
            await auth.InvalidateAuthentication(log.FacilityId, requestStartedUtc, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The 401 still has to reach the caller, so a failure here only costs the token refresh.
            _logger.LogWarning(ex,
                               "Could not discard the cached credential for facility {FacilityId} after a 401.",
                               log.FacilityId.SanitizeForLog());
        }
    }    
}

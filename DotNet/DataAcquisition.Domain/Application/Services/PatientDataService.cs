using System.Diagnostics;
using System.Net;
using Confluent.Kafka;
using DataAcquisition.Domain.Application.Models;
using Hl7.Fhir.Model;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Factories;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Configuration;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Requests;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi.Commands;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Models.Enums;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Models.QueryConfig;
using LantanaGroup.Link.DataAcquisition.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Medallion.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RequestStatus = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.RequestStatus;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using ResourceType = Hl7.Fhir.Model.ResourceType;
using StringComparison = System.StringComparison;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services;

public interface IPatientDataService
{
    Task CreateLogEntries(GetPatientDataRequest request, CancellationToken cancellationToken);

    Task<List<Resource>> ValidateFacilityConnection(GetPatientDataRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Executes the log request for data acquisition.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="MissingFacilityConfigurationException"></exception>
    /// <exception cref="NotSupportedException"></exception>
    Task ExecuteLogRequest(AcquisitionRequest request, CancellationToken cancellationToken);
}

public class PatientDataService : IPatientDataService
{
    private readonly IDatabase _database;

    private readonly ILogger<PatientDataService> _logger;
    private readonly IFhirQueryConfigurationQueries _fhirQueryQueries;
    private readonly IQueryPlanQueries _queryPlanQueries;
    private readonly IQueryListProcessor _queryListProcessor;
    private readonly ProducerConfig _producerConfig;
    private readonly IReadFhirCommand _readFhirCommand;
    private readonly IDataAcquisitionLogManager _dataAcquisitionLogManager;
    private readonly IDataAcquisitionLogQueries _dataAcquisitionLogQueries;
    private readonly ILocationMappingService _locationMappingService;
    private readonly IFhirApiService _fhirApiService;
    private readonly IReferenceResourceService _referenceResourceService;
    private readonly IDistributedSemaphoreProvider _distributedSemaphoreProvider;
    private readonly IPatientCensusService _patientCensusService;
    private readonly IScheduledReportManager _scheduledReportManager;
    private readonly IDataAcquisitionServiceMetrics _metrics;
    private readonly IOptionsMonitor<TelemetrySettings> _telemetrySettings;
    private readonly IResourceCache _resourceCache;

    public PatientDataService(
        IDatabase database,
        ILogger<PatientDataService> logger,
        IFhirQueryConfigurationQueries fhirQueryQueries,
        IQueryPlanQueries queryPlanQueries,
        IQueryListProcessor queryListProcessor,
        IReadFhirCommand readFhirCommand,
        IDataAcquisitionLogManager dataAcquisitionLogManager,
        IDataAcquisitionLogQueries dataAcquisitionLogQueries,
        ILocationMappingService locationMappingService,
        IFhirApiService fhirApiService,
        IReferenceResourceService referenceResourceService,
        IDistributedSemaphoreProvider distributedSemaphoreProvider,
        IServiceProvider serviceProvider,
        IPatientCensusService patientCensusService,
        IScheduledReportManager scheduledReportManager,
        IDataAcquisitionServiceMetrics metrics,
        IOptionsMonitor<TelemetrySettings> telemetrySettings,
        IResourceCache resourceCache)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _resourceCache = resourceCache ?? throw new ArgumentNullException(nameof(resourceCache));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _fhirQueryQueries = fhirQueryQueries;
        _queryPlanQueries = queryPlanQueries;

        _producerConfig = new ProducerConfig();
        _producerConfig.CompressionType = CompressionType.Zstd;

        _queryListProcessor = queryListProcessor ?? throw new ArgumentNullException(nameof(queryListProcessor));


        _readFhirCommand = readFhirCommand ?? throw new ArgumentNullException(nameof(readFhirCommand));
        _dataAcquisitionLogManager = dataAcquisitionLogManager ??
                                     throw new ArgumentNullException(nameof(dataAcquisitionLogManager));
        _dataAcquisitionLogQueries = dataAcquisitionLogQueries ??
                                     throw new ArgumentNullException(nameof(dataAcquisitionLogQueries));
        _locationMappingService = locationMappingService ?? throw new ArgumentNullException(nameof(locationMappingService));
        _fhirApiService = fhirApiService ?? throw new ArgumentNullException(nameof(fhirApiService));
        _referenceResourceService = referenceResourceService ?? throw new ArgumentNullException(nameof(referenceResourceService));
        _scheduledReportManager = scheduledReportManager ?? throw new ArgumentNullException(nameof(scheduledReportManager));
        _distributedSemaphoreProvider = distributedSemaphoreProvider ??
                                        throw new ArgumentNullException(nameof(distributedSemaphoreProvider));
        _patientCensusService = patientCensusService ?? throw new ArgumentNullException(nameof(patientCensusService));
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));
        _telemetrySettings = telemetrySettings ?? throw new ArgumentNullException(nameof(telemetrySettings));
    }

    public async Task<List<Resource>> ValidateFacilityConnection(GetPatientDataRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        var authenticationConfig =
            await _fhirQueryQueries.GetAuthenticationConfigurationByFacilityId(request.FacilityId, cancellationToken);
        var queryConfig = await _fhirQueryQueries.GetByFacilityIdAsync(request.FacilityId, cancellationToken);

        var patient = await _readFhirCommand.ExecuteAsync(
            new ReadFhirCommandRequest(
                request.FacilityId,
                ResourceType.Patient,
                TEMPORARYPatientIdPart(request.ConsumeResult.Value.PatientId),
                queryConfig.FhirServerBaseUrl,
                queryConfig,
                request.ConsumeResult.Value.ScheduledReports.FirstOrDefault()?.ReportTrackingId),
            cancellationToken);

        var queryPlan = (await _queryPlanQueries.SearchAsync(new SearchQueryPlanModel
        {
            FacilityId = request.FacilityId
        })).Records.FirstOrDefault();

        if (queryPlan == null)
            throw new MissingFacilityConfigurationException("Query Plan not found.");

        var resources = new List<Resource>();

        var initialQueries = queryPlan.InitialQueries.OrderBy(x => x.Key);
        var supplementalQueries = queryPlan.SupplementalQueries.OrderBy(x => x.Key);

        var referenceTypes = queryPlan.InitialQueries.Values.OfType<ReferenceQueryConfig>().Select(x => x.ResourceType)
            .Distinct().ToList();
        referenceTypes.AddRange(queryPlan.SupplementalQueries.Values.OfType<ReferenceQueryConfig>()
            .Select(x => x.ResourceType).Distinct().ToList());

        resources.AddRange(await _queryListProcessor.ExecuteFacilityValidationRequest(
            queryPlan.InitialQueries.OrderBy(x => x.Key),
            request,
            queryConfig,
            request.ConsumeResult.Value.ScheduledReports.FirstOrDefault(),
            queryPlan,
            referenceTypes,
            QueryPlanType.Initial.ToString()));

        resources.AddRange(await _queryListProcessor.ExecuteFacilityValidationRequest(
            queryPlan.SupplementalQueries.OrderBy(x => x.Key),
            request,
            queryConfig,
            request.ConsumeResult.Value.ScheduledReports.FirstOrDefault(),
            queryPlan,
            referenceTypes,
            QueryPlanType.Supplemental.ToString()));

        return resources;
    }

    public async Task CreateLogEntries(GetPatientDataRequest request, CancellationToken cancellationToken)
    {
        if (request == null)
            throw new ArgumentNullException(nameof(request));

        var dataAcqRequested = request.ConsumeResult.Message.Value;

        FhirQueryConfigurationModel? fhirQueryConfiguration = null;
        QueryPlanModel? queryPlan = null;

        if (dataAcqRequested == null || string.IsNullOrWhiteSpace(dataAcqRequested.PatientId) ||
            string.IsNullOrWhiteSpace(request.FacilityId))
        {
            throw new ArgumentException("Invalid request data. PatientId and FacilityId must be provided.");
        }

        try
        {
            fhirQueryConfiguration =
                await _fhirQueryQueries.GetByFacilityIdAsync(request.FacilityId, cancellationToken);

            if (fhirQueryConfiguration != null)
            {
                Frequency reportableEventTranslation =
                    ReportableEventToQueryPlanTypeFactory.GenerateQueryPlanTypeFromReportableEvent(request.ConsumeResult
                        .Value.ReportableEvent);

                queryPlan = (await _queryPlanQueries.SearchAsync(new SearchQueryPlanModel
                {
                    FacilityId = request.FacilityId,
                    Type = reportableEventTranslation
                })).Records.FirstOrDefault();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving configuration for facility {FacilityId}", request.FacilityId);
            throw;
        }

        Patient patient = null;
        var patientId = TEMPORARYPatientIdPart(dataAcqRequested.PatientId);

        var traceId = Activity.Current?.TraceId.ToHexString();
        var spanId = Activity.Current?.SpanId.ToHexString();
        var traceAndSpanDelimited = (traceId != null && spanId != null)
            ? $"{traceId}|{spanId}"
            : null;

        // Missing configuration is a terminal, non-retryable condition. Instead of throwing
        // (which would cause the listener to enter a transient retry loop), record the failure
        // by creating ConfigurationMissing log entries — mirroring the AcquisitionProcessingJob
        // behavior for missing configuration.
        if (fhirQueryConfiguration == null || queryPlan == null)
        {
            var note = fhirQueryConfiguration == null
                ? $"No FhirQueryConfiguration found for FacilityId: {request.FacilityId}."
                : $"No QueryPlan found for FacilityId: {request.FacilityId}.";

            _logger.LogWarning(
                "Missing facility configuration for facility {FacilityId}. Creating terminal ConfigurationMissing log entries. Reason: {Reason}",
                request.FacilityId, note);

            await CreateMissingConfigurationLogEntries(request, traceAndSpanDelimited, note, cancellationToken);
            return;
        }

        var isOrganizationLocationConfigurationEnabled =
            await _locationMappingService.IsConfigured(request.FacilityId, cancellationToken);

        var initialQueries =
            OrderInitialQueries(queryPlan.InitialQueries, isOrganizationLocationConfigurationEnabled);
        var supplementalQueries =
            queryPlan.SupplementalQueries.OrderBy(x => int.TryParse(x.Key, out int num) ? num : int.MaxValue);

        var referenceStrTypes = queryPlan.InitialQueries.Values.OfType<ReferenceQueryConfig>()
            .Select(x => x.ResourceType).Distinct().ToList();
        referenceStrTypes.AddRange(queryPlan.SupplementalQueries.Values.OfType<ReferenceQueryConfig>()
            .Select(x => x.ResourceType).Distinct().ToList());

        var referenceTypes = referenceStrTypes.Select(x =>
            new ResourceReferenceType
            {
                FacilityId = request.FacilityId,
                QueryPhase = QueryPhaseUtilities.ToDomain(request.ConsumeResult.Value.QueryType),
                ResourceType = x,
            }).ToList();

        // Every report's logs for this correlation are written under the correlation's lock, so a resource cache
        // purge for one report cannot check for live logs and delete the shared cache entries between this
        // request's reports. See ResourceCacheCorrelationLock.
        await using var correlationLock = await AcquireCorrelationLockAsync(request.CorrelationId, cancellationToken);

        int totalLogsCreated = 0;

        foreach (var schedReport in request.ConsumeResult.Message.Value.ScheduledReports)
        {
            // Ensure the ScheduledReport row exists (concurrency-safe, deduplicated by ReportTrackingId).
            if (!string.IsNullOrWhiteSpace(schedReport.ReportTrackingId))
            {
                await _scheduledReportManager.EnsureCreatedAsync(schedReport, cancellationToken);
            }

            if (request.QueryPlanType == QueryPlanType.Initial)
            {
                var priority = schedReport.Frequency == Frequency.Daily
                    ? AcquisitionPriority.High
                    : AcquisitionPriority.Normal;

                try
                {
                    await _dataAcquisitionLogManager.CreateAsync(
                        new CreateDataAcquisitionLogModel
                        {
                            FacilityId = request.FacilityId,
                            CorrelationId = request.CorrelationId,
                            PatientId = request.ConsumeResult.Message.Value.PatientId,
                            Priority = priority,
                            ExecutionDate = DateTime.UtcNow,
                            ReportableEvent = request.ConsumeResult.Message.Value.ReportableEvent,
                            Status = RequestStatus.Pending,
                            FhirVersion = "R4",
                            QueryType = FhirQueryType.Read,
                            QueryPhase =
                                QueryPhaseUtilities.ToDomain(request.ConsumeResult.Message.Value.QueryType),
                            ReportTrackingId = schedReport.ReportTrackingId,
                            TraceId = traceAndSpanDelimited,
                            FhirQuery = new List<CreateFhirQueryModel>
                            {
                                new CreateFhirQueryModel
                                {
                                    QueryType = FhirQueryType.Read,
                                    ResourceTypes = new List<ResourceType> { ResourceType.Patient },
                                    QueryParameters = new List<string>(),
                                    FacilityId = request.FacilityId,
                                    ResourceReferenceTypes = referenceTypes.Select(x =>
                                        new CreateResourceReferenceTypeModel
                                        {
                                            FacilityId = request.FacilityId,
                                            QueryPhase =
                                                QueryPhaseUtilities.ToDomain(request.ConsumeResult.Message.Value
                                                    .QueryType),
                                            ResourceType = x.ResourceType,
                                        }).ToList(),
                                }
                            },
                        }, cancellationToken);

                    totalLogsCreated++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Error creating log entry for facility {FacilityId} and patient {PatientId}",
                        request.FacilityId.Sanitize(), dataAcqRequested.PatientId);

                    throw;
                }
            }

            try
            {
                totalLogsCreated += await _queryListProcessor.Process(
                    dataAcqRequested.QueryType.Equals("Initial", StringComparison.InvariantCultureIgnoreCase)
                        ? initialQueries
                        : supplementalQueries,
                    request,
                    fhirQueryConfiguration,
                    queryPlan,
                    referenceTypes,
                    dataAcqRequested.QueryType.Equals("Initial", StringComparison.InvariantCultureIgnoreCase)
                        ? QueryPlanType.Initial.ToString()
                        : QueryPlanType.Supplemental.ToString(),
                    schedReport,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving data from EHR for facility: {FacilityId}",
                    request.FacilityId);
                throw;
            }
        }

        // All logs committed — stamp the sibling count so workers know the full set exists.
        if (totalLogsCreated > 0)
        {
            var queryPhase = QueryPhaseUtilities.ToDomain(request.ConsumeResult.Value.QueryType);
            await _dataAcquisitionLogManager.StampSiblingCountAsync(
                request.FacilityId,
                request.CorrelationId,
                queryPhase,
                totalLogsCreated,
                cancellationToken);
        }
    }

    /// <summary>How long log creation waits for a resource cache purge that holds the correlation's lock.</summary>
    private static readonly TimeSpan CorrelationLockWait = TimeSpan.FromMinutes(2);

    private async Task<IDistributedSynchronizationHandle?> AcquireCorrelationLockAsync(
        string? correlationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            return null;
        }

        var handle = await _distributedSemaphoreProvider
            .CreateSemaphore(ResourceCacheCorrelationLock.Name(correlationId), maxCount: 1)
            .TryAcquireAsync(CorrelationLockWait, cancellationToken);

        // A purge holds the lock for the length of one batch, so this is not expected. Failing lets the message
        // be retried, which is safer than writing logs a purge could still delete the cache entries of.
        return handle ?? throw new TimeoutException(
            $"The resource cache lock for correlation {correlationId.Sanitize()} was not free within {CorrelationLockWait.TotalSeconds:0}s.");
    }

    private static IOrderedEnumerable<KeyValuePair<string, IQueryConfig>> OrderInitialQueries(
        Dictionary<string, IQueryConfig> queries,
        bool prioritizeOrganizationLocationDependencies)
    {
        return queries.OrderBy(x =>
            prioritizeOrganizationLocationDependencies
                ? GetOrganizationLocationPriority(x.Value)
                : 0)
            .ThenBy(x => int.TryParse(x.Key, out int num) ? num : int.MaxValue)
            .ThenBy(x => x.Key, StringComparer.Ordinal);
    }

    private static int GetOrganizationLocationPriority(IQueryConfig queryConfig)
    {
        var resourceType = queryConfig switch
        {
            ParameterQueryConfig parameterQueryConfig => parameterQueryConfig.ResourceType,
            ReferenceQueryConfig referenceQueryConfig => referenceQueryConfig.ResourceType,
            _ => string.Empty
        };

        return resourceType switch
        {
            nameof(ResourceType.Patient) => 0,
            nameof(ResourceType.Encounter) => 1,
            nameof(ResourceType.Location) => 2,
            _ => 3
        };
    }

    /// <summary>
    /// Creates terminal ConfigurationMissing log entries when the facility has no FhirQueryConfiguration
    /// or QueryPlan defined. Mirrors the missing-config handling in AcquisitionProcessingJob so the
    /// listener does not enter a transient retry loop on a non-recoverable configuration error.
    /// </summary>
    private async Task CreateMissingConfigurationLogEntries(
        GetPatientDataRequest request,
        string? traceAndSpanDelimited,
        string note,
        CancellationToken cancellationToken)
    {
        var dataAcqRequested = request.ConsumeResult.Message.Value;
        var queryPhase = QueryPhaseUtilities.ToDomain(request.ConsumeResult.Value.QueryType);

        var scheduledReports = dataAcqRequested.ScheduledReports != null && dataAcqRequested.ScheduledReports.Any()
            ? dataAcqRequested.ScheduledReports.ToList()
            : new List<ScheduledReport> { null };

        var createdCount = 0;
        foreach (var schedReport in scheduledReports)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var priority = schedReport != null && schedReport.Frequency == Frequency.Daily
                ? AcquisitionPriority.High
                : AcquisitionPriority.Normal;

            try
            {
                if (schedReport != null && !string.IsNullOrWhiteSpace(schedReport.ReportTrackingId))
                {
                    await _scheduledReportManager.EnsureCreatedAsync(schedReport, cancellationToken);
                }

                await _dataAcquisitionLogManager.CreateAsync(
                    new CreateDataAcquisitionLogModel
                    {
                        FacilityId = request.FacilityId,
                        CorrelationId = request.CorrelationId,
                        PatientId = dataAcqRequested.PatientId,
                        Priority = priority,
                        ExecutionDate = DateTime.UtcNow,
                        ReportableEvent = dataAcqRequested.ReportableEvent,
                        Status = RequestStatus.ConfigurationMissing,
                        FhirVersion = "R4",
                        QueryType = FhirQueryType.Read,
                        QueryPhase = queryPhase,
                        ReportTrackingId = schedReport?.ReportTrackingId,
                        TraceId = traceAndSpanDelimited,
                        Notes = new List<string> { note },
                        FhirQuery = new List<CreateFhirQueryModel>(),
                    }, cancellationToken);
                createdCount++;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error creating ConfigurationMissing log entry for facility {FacilityId} and patient {PatientId}",
                    request.FacilityId.SanitizeForLog(), dataAcqRequested.PatientId.SanitizeForLog());
                throw;
            }
        }

        // No worker will execute these terminal logs. Make them visible to tail recovery so it
        // can publish the failed phase and close the group without sending ResourcesAcquired.
        await _dataAcquisitionLogManager.StampSiblingCountAsync(request.FacilityId, request.CorrelationId,
            queryPhase, createdCount, cancellationToken);
    }

    /// <summary>
    /// Executes the log request for data acquisition.
    /// </summary>
    /// <param name="request"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    /// <exception cref="ArgumentException"></exception>
    /// <exception cref="MissingFacilityConfigurationException"></exception>
    /// <exception cref="NotSupportedException"></exception>
    public async Task ExecuteLogRequest(AcquisitionRequest request, CancellationToken cancellationToken = default)
    {
        if (request == null)
        {
            throw new ArgumentNullException(nameof(request));
        }

        var log = await _dataAcquisitionLogQueries.GetAsync(request.logId, cancellationToken);
        if (log == null)
        {
            throw new ArgumentException($"Log with ID {request.logId} does not exist.");
        }

        if (log.ExecutionDate > DateTime.UtcNow)
        {
            await DeferUntilExecutionDateAsync(log, cancellationToken);
            return;
        }

        // Read once the log is Processing and reused by the failure handlers below, which fall back to the
        // default retry limit until it is loaded.
        FhirQueryConfigurationModel? fhirQueryConfiguration = null;

        // The notes loaded from the database are replaced; this collection gathers the notes added by this
        // execution, which the success and failure handlers below both save.
        log.Notes = new List<string>();

        // Gathers the references discovered in this execution. Declared here so that a final failure can save them.
        var referenceAccumulator = new DiscoveredReferenceAccumulator();

        try
        {
            ValidateLogQueries(log, request.facilityId);

            if (log.IsCensus)
            {
                await _patientCensusService.RetrieveListData(log, true, cancellationToken);
                return;
            }

            using var activity = StartExecutionActivity(log);

            if (!await TryMarkProcessingAsync(log, request, cancellationToken))
            {
                return;
            }

            using var duration = _metrics.MeasureDataRequestDuration(BuildMetricTags(log));
            var stopwatch = Stopwatch.StartNew();

            fhirQueryConfiguration = await _fhirQueryQueries.GetByFacilityIdAsync(log.FacilityId, cancellationToken);
            if (fhirQueryConfiguration == null)
            {
                throw new MissingFacilityConfigurationException($"No configuration for {log.FacilityId} exists.");
            }

            var result = await AcquireResourcesAsync(log,
                                                     fhirQueryConfiguration,
                                                     referenceAccumulator,
                                                     cancellationToken);
            await RecordSuccessAsync(log, result, stopwatch, cancellationToken);
        }
        catch (OpOutcomeException ex)
        {
            await RecordFhirOutcomeAsync(log, ex, fhirQueryConfiguration, referenceAccumulator, cancellationToken);
        }
        catch (TooManyRequestsException ex)
        {
            await RecordThrottleAsync(log, ex, cancellationToken);
        }
        catch (Exception ex)
        {
            await RecordUnexpectedFailureAsync(log,
                                               ex,
                                               fhirQueryConfiguration,
                                               referenceAccumulator,
                                               cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Parks a log whose execution date has not arrived yet so the processing job picks it up later.
    /// </summary>
    private async Task DeferUntilExecutionDateAsync(DataAcquisitionLogModel log, CancellationToken cancellationToken)
    {
        log.RetryAttempts ??= 0;
        log.Status = RequestStatus.Pending;
        var newNote = $"[{DateTime.UtcNow}] Processing delay encountered. Retrying at {log.ExecutionDate}. See application logs for details.";

        await _dataAcquisitionLogManager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            RetryAttempts = log.RetryAttempts,
            ExecutionDate = log.ExecutionDate,
            Status = log.Status,
            NewNotes = [newNote],
            CompletionDate = log.CompletionDate,
            CompletionTimeMilliseconds = log.CompletionTimeMilliseconds,
            TraceId = log.TraceId
        }, cancellationToken);
    }

    private static void ValidateLogQueries(DataAcquisitionLogModel log, string facilityId)
    {
        if (!log.FacilityId.Equals(facilityId, StringComparison.InvariantCultureIgnoreCase))
        {
            throw new ArgumentException(
                $"Facility ID {facilityId} does not match log's facility ID {log.FacilityId}.");
        }

        if (log.FhirQuery == null || !log.FhirQuery.Any())
        {
            throw new ArgumentException($"Log with ID {log.Id} does not have any FHIR queries defined.");
        }

        if (log.FhirQuery.Any(x => x.ResourceTypes == null || !x.ResourceTypes.Any()))
        {
            throw new ArgumentException($"Log with ID {log.Id} has a FHIR query with no resource types defined.");
        }

        // A non-reference Search without parameters would query the whole resource type.
        if (log.FhirQuery.Any(x => x.QueryType == FhirQueryType.Search &&
                                   !(x.IsReference ?? false) &&
                                   (x.QueryParameters == null || !x.QueryParameters.Any())))
        {
            throw new ArgumentException(
                $"Log with ID {log.Id} has a FHIR query of type 'Search' without any query parameters defined.");
        }
    }

    /// <summary>
    /// Starts the execution span, parented on the trace and span ids carried by the log when they are well formed.
    /// </summary>
    private Activity? StartExecutionActivity(DataAcquisitionLogModel log)
    {
        ActivityContext parentContext = default;

        if (!string.IsNullOrWhiteSpace(log.TraceId))
        {
            var parts = log.TraceId.Split('|');
            if (parts.Length == 2 &&
                parts[0].Length == 32 && IsValidHex(parts[0]) &&
                parts[1].Length == 16 && IsValidHex(parts[1]))
            {
                try
                {
                    var traceId = ActivityTraceId.CreateFromString(parts[0].AsSpan());
                    var spanId = ActivitySpanId.CreateFromString(parts[1].AsSpan());

                    parentContext = new ActivityContext(traceId, spanId, ActivityTraceFlags.Recorded);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to parse combined TraceId/SpanId {TraceId} for log {LogId}",
                        log.TraceId.Sanitize(), log.Id);
                }
            }
            else
            {
                _logger.LogWarning("Invalid combined TraceId format (expected 32-16 hex chars) for log {LogId}",
                    log.Id);
            }
        }

        var activity = ServiceActivitySource.Instance.StartActivity(
            "PatientDataService.ExecuteLogRequest",
            ActivityKind.Internal,
            parentContext);

        activity?.SetTag(DiagnosticNames.DataAcquisitionLogId, log.Id.ToString());
        activity?.SetTag(DiagnosticNames.FacilityId, log.FacilityId);
        activity?.SetTag(DiagnosticNames.CorrelationId, log.CorrelationId ?? string.Empty);
        activity?.SetTag(DiagnosticNames.ReportTrackingId, log.ReportTrackingId ?? string.Empty);
        activity?.SetTag(DiagnosticNames.PatientId, log.PatientId?.Sanitize());

        return activity;
    }

    /// <summary>
    /// Atomically moves the log from Queued to Processing. Returns false when another worker already owns it.
    /// </summary>
    private async Task<bool> TryMarkProcessingAsync(DataAcquisitionLogModel log,
                                                    AcquisitionRequest request,
                                                    CancellationToken cancellationToken)
    {
        if (!request.ignoreStatusConstraint && log.Status != RequestStatus.Queued)
        {
            throw new ArgumentException(
                $"Log with ID {log.Id} is not in a queued state. Current status: {log.Status}");
        }

        var allowedStatuses = new List<RequestStatus> { RequestStatus.Queued };
        if (request.ignoreStatusConstraint && log.Status.HasValue)
        {
            allowedStatuses.Add(log.Status.Value);
        }

        var successfullyUpdatedLog = await _dataAcquisitionLogManager.TrySetLogStatusAsync(log.Id,
            allowedStatuses, RequestStatus.Processing,
            cancellationToken: cancellationToken);

        if (successfullyUpdatedLog)
        {
            log.Status = RequestStatus.Processing;
            return true;
        }

        // Diagnostic: the atomic Queued->Processing transition didn't match any row.
        var currentDbStatus = (await _dataAcquisitionLogQueries.GetAsync(log.Id, cancellationToken))?.Status;

        _logger.LogWarning(
            "Queued->Processing transition skipped for LogId {LogId}. " +
            "Fetched status was {FetchedStatus}; current DB status is {DbStatus}. " +
            "Another worker likely owns this log now.",
            log.Id.SanitizeForLog(), log.Status.SanitizeForLog(), currentDbStatus.SanitizeForLog());

        return false;
    }

    private List<KeyValuePair<string, object?>> BuildMetricTags(DataAcquisitionLogModel log)
    {
        var tags = new List<KeyValuePair<string, object?>>
        {
            new KeyValuePair<string, object?>(DiagnosticNames.FacilityId, log.FacilityId),
            new KeyValuePair<string, object?>(DiagnosticNames.Phase, DiagnosticNames.NormalizePhase(log.QueryPhase?.ToString()))
        };

        if (_telemetrySettings.CurrentValue.PatientTags)
        {
            tags.Add(new KeyValuePair<string, object?>("patient_id", log.PatientId));
            tags.Add(new KeyValuePair<string, object?>("correlation_id", log.CorrelationId));
        }

        return tags;
    }

    /// <summary>
    /// Runs the log's FHIR queries and drains any discovered references. The only place this service talks to the EHR.
    /// </summary>
    private async Task<AcquisitionResult> AcquireResourcesAsync(DataAcquisitionLogModel log,
                                                                 FhirQueryConfigurationModel fhirQueryConfiguration,
                                                                 DiscoveredReferenceAccumulator referenceAccumulator,
                                                                 CancellationToken cancellationToken)
    {
        // HashSet to hold unique resource ids emitted during execution.
        var resourceIds = new HashSet<string>();
        var skipFetch = false;

        // The accumulator collects references discovered while paging through this primary
        // log's bundles. Drained once at the end of the fetch loop into the
        // single durable same-phase reference log per (correlation, type).
        var isReferenceLog = log.FhirQuery.Any(q => q.IsReference.GetValueOrDefault());
        var pendingReferenceIdsAdded = 0;

        if (isReferenceLog)
        {
            var preparedReferenceLog = await _referenceResourceService.PrepareReferenceLogExecutionAsync(
                log,
                referenceAccumulator,
                cancellationToken);

            foreach (var resourceId in preparedReferenceLog.ResourceIds)
            {
                resourceIds.Add(resourceId);
            }

            // Kept on the log itself, so that they are saved when the fetch below fails for good.
            log.ResourceAcquiredIds ??= new List<string>();
            log.ResourceAcquiredIds.AddRange(preparedReferenceLog.ResourceIds);
            AddExecutionNotes(log, preparedReferenceLog.Notes);

            skipFetch = preparedReferenceLog.SkipFetch;
        }

        // Execute the log's FHIR queries.
        foreach (var fhirQuery in log.FhirQuery.ToList())
        {
            if (skipFetch)
            {
                break;
            }

            if ((fhirQuery.QueryType == FhirQueryType.Search ||
                 fhirQuery.QueryType == FhirQueryType.SearchPost) && !log.IsCensus)
            {
                var idParams = fhirQuery.QueryParameters?
                    .Where(x => x.StartsWith("_id=", StringComparison.InvariantCultureIgnoreCase)).ToList() ?? [];
                if (idParams.Any())
                {
                    var ids = new List<string>();
                    foreach (var idParam in idParams)
                    {
                        var splitIds = idParam.Substring(4).Trim().Split(',');
                        ids.AddRange(splitIds);
                    }

                    ids = ids.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();

                    if (!ids.Any())
                    {
                        AddExecutionNotes(log,
                                          [$"[{DateTime.UtcNow}] No IDs found in _id query parameter for " +
                                           $"{fhirQuery.QueryType} FHIR query. Marking log as Completed."]);
                        skipFetch = true;
                    }
                }
            }

            if (skipFetch)
            {
                continue;
            }

            foreach (var resourceType in fhirQuery.ResourceTypes)
            {
                if (fhirQuery.QueryType == FhirQueryType.Read)
                {
                    var ids = await _fhirApiService.ExecuteRead(log, fhirQuery, resourceType,
                        fhirQueryConfiguration, referenceAccumulator, cancellationToken);
                    if (ids != null)
                    {
                        resourceIds.UnionWith(ids);
                    }
                }
                else if (fhirQuery.QueryType == FhirQueryType.Search ||
                         fhirQuery.QueryType == FhirQueryType.SearchPost)
                {
                    var ids = await _fhirApiService.ExecuteSearch(log, fhirQuery, fhirQueryConfiguration,
                        resourceType, referenceAccumulator, cancellationToken);
                    if (ids != null)
                    {
                        resourceIds.UnionWith(ids);
                    }
                }
                else if (fhirQuery.QueryType == FhirQueryType.BulkDataRequest ||
                         fhirQuery.QueryType == FhirQueryType.BulkDataPoll)
                {
                    throw new NotSupportedException("Bulk Data is currently not supported.");
                }
            }
        }

        // Drain discovered references into the single durable same-phase
        // reference log per (correlation, type) before this primary goes terminal.
        if (referenceAccumulator.HasAny)
        {
            pendingReferenceIdsAdded = await _referenceResourceService.FetchAndPersistAsync(
                log, referenceAccumulator, cancellationToken);
        }

        return new AcquisitionResult(resourceIds, skipFetch, isReferenceLog, pendingReferenceIdsAdded);
    }

    /// <summary>
    /// Persists the terminal state of a successful execution, or sends a reference log back to Pending when it
    /// discovered more references to fetch.
    /// </summary>
    private async Task RecordSuccessAsync(DataAcquisitionLogModel log,
                                          AcquisitionResult result,
                                          Stopwatch stopwatch,
                                          CancellationToken cancellationToken)
    {
        stopwatch.Stop();

        var newNotes = new List<string>(log.Notes ?? []);

        if (result.IsReferenceLog && result.PendingReferenceIdsAdded > 0)
        {
            newNotes.Add($"[{DateTime.UtcNow}] Reference log discovered {result.PendingReferenceIdsAdded} new reference(s) during execution. Setting status back to Pending for re-execution.");
            log.Status = RequestStatus.Pending;
        }
        else
        {
            log.CompletionTimeMilliseconds = stopwatch.ElapsedMilliseconds;
            log.CompletionDate = DateTime.UtcNow;
            log.Status = result.SkipFetch && !result.IsReferenceLog ? RequestStatus.Skipped : RequestStatus.Completed;
        }

        // The durability barrier, and it has to precede the status write rather than follow
        // it: once this log is terminal any pod can complete the tail and advertise the keys
        // below, and the durable writes for them are still on this pod's background queue.
        // A final failure also persists ResourceAcquiredIds, behind the same barrier, in
        // HandOverPartialResultsAsync.
        //
        // Scoped to the keys this log wrote, and to the resources it wrote into them. Sibling
        // logs that return the same type share a key, and a hand-off can merge their writes
        // into one, so a failure on the key may be this log's or a sibling's. Passing this
        // log's own ids means it is failed exactly when its resources did not land. Acquired
        // ids are "ResourceType/resourceId", which is what both the cache key and the writer's
        // failure record are built from.
        await _resourceCache.WaitForDurableAsync(CacheKeysFor(log, result.ResourceIds),
                                                 result.ResourceIds,
                                                 cancellationToken);

        await _dataAcquisitionLogManager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            RetryAttempts = log.RetryAttempts,
            ResourceAcquiredIds = result.ResourceIds.ToList(),
            CompletionDate = log.CompletionDate,
            CompletionTimeMilliseconds = log.CompletionTimeMilliseconds,
            TraceId = log.TraceId,
            ExecutionDate = log.ExecutionDate,
            NewNotes = newNotes.Count > 0 ? newNotes : null,
            Status = log.Status,
        }, cancellationToken);
    }

    /// <summary>
    /// Records the outcome of a FHIR OperationOutcome response: 404 and 410 on a read complete the log, 404 and 410
    /// on a search mark it MaxRetriesReached without a retry, a 403 or a second 401 marks it AccessDenied, and
    /// anything else is retried. See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private async Task RecordFhirOutcomeAsync(DataAcquisitionLogModel log,
                                              OpOutcomeException ex,
                                              FhirQueryConfigurationModel? fhirQueryConfiguration,
                                              DiscoveredReferenceAccumulator referenceAccumulator,
                                              CancellationToken cancellationToken)
    {
        var resourceTypes = string.Join(", ", log.FhirQuery
            .SelectMany(q => q.ResourceTypes)
            .Distinct()
            .Select(t => t.ToString()));

        _logger.LogWarning(ex, "OperationOutcome encountered for facility {FacilityId}", log.FacilityId.Sanitize());

        string? newNote = null;

        if (ex.StatusCode is (HttpStatusCode.NotFound or HttpStatusCode.Gone) && !ex.IsSearch)
        {
            log.Status = RequestStatus.Completed;
            log.CompletionDate = DateTime.UtcNow;
        }
        else if (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            // FHIR answers a search that matches nothing with 200 and an empty bundle, so a 404 or 410 on a
            // search means that the server rejected the request, and the same request gets the same answer.
            log.RetryAttempts = (log.RetryAttempts ?? 0) + 1;
            log.Status = RequestStatus.MaxRetriesReached;
            log.CompletionDate = DateTime.UtcNow;
            newNote = $"[{DateTime.UtcNow}] {OutcomeNotePrefix(ex.StatusCode)} on a search for {resourceTypes}. " +
                      "Not retried: a search that finds nothing answers 200, so the FHIR server rejected the " +
                      "request. See application logs for details.";
        }
        else if (ex.StatusCode == HttpStatusCode.Forbidden)
        {
            log.RetryAttempts = (log.RetryAttempts ?? 0) + 1;
            log.Status = RequestStatus.AccessDenied;
            log.CompletionDate = DateTime.UtcNow;
            newNote = $"[{DateTime.UtcNow}] HTTP {ex.StatusCode} from the FHIR server for {resourceTypes}. " +
                      "Not retried: the server denied access to this resource type. " +
                      "Check the facility's EHR app registration.";
        }
        else if (ex.StatusCode == HttpStatusCode.Unauthorized &&
                 await _dataAcquisitionLogQueries.HasNoteContainingAsync(log.Id,
                                                                         OutcomeNotePrefix(HttpStatusCode.Unauthorized),
                                                                         cancellationToken))
        {
            // An earlier attempt on this log already got a 401 and was retried, by then with a token that had
            // not been near expiry, so the credentials themselves are being rejected.
            log.RetryAttempts = (log.RetryAttempts ?? 0) + 1;
            log.Status = RequestStatus.AccessDenied;
            log.CompletionDate = DateTime.UtcNow;
            newNote = $"[{DateTime.UtcNow}] HTTP {ex.StatusCode} from the FHIR server for {resourceTypes}. " +
                      "Not retried again: the facility's FHIR credentials were rejected on the retry as well. " +
                      "Check the facility's authentication configuration.";
        }
        else
        {
            var maxRetryAttempts = fhirQueryConfiguration?.MaxRetries ?? DataAcquisitionLog.MaxRetryAttempts;

            log.RetryAttempts ??= 0;
            log.RetryAttempts++;

            if (log.RetryAttempts >= maxRetryAttempts)
            {
                log.Status = RequestStatus.MaxRetriesReached;
                newNote = $"[{DateTime.UtcNow}] {OutcomeNotePrefix(ex.StatusCode)}: Maximum retry attempts reached ({maxRetryAttempts}).";
            }
            else
            {
                log.Status = RequestStatus.Failed;
                newNote = $"[{DateTime.UtcNow}] {OutcomeNotePrefix(ex.StatusCode)}: Retrying. Attempt {log.RetryAttempts}.";
            }
        }

        var acquiredIds = await HandOverPartialResultsAsync(log, referenceAccumulator, cancellationToken);

        await _dataAcquisitionLogManager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            RetryAttempts = log.RetryAttempts,
            ResourceAcquiredIds = acquiredIds,
            CompletionDate = log.CompletionDate,
            CompletionTimeMilliseconds = log.CompletionTimeMilliseconds,
            TraceId = log.TraceId,
            ExecutionDate = log.ExecutionDate,
            NewNotes = WithExecutionNotes(log, newNote),
            Status = log.Status,
        }, cancellationToken);
    }

    /// <summary>
    /// Hands over what a log acquired before it failed for good: saves the references it discovered for the
    /// reference logs, and returns the acquired ids to save with the final status. Returns null when the log will
    /// be retried or when there is nothing safe to hand over.
    /// See dev-docs/data-acquisition-id-batching.md.
    /// </summary>
    private async Task<List<string>?> HandOverPartialResultsAsync(DataAcquisitionLogModel log,
                                                                  DiscoveredReferenceAccumulator referenceAccumulator,
                                                                  CancellationToken cancellationToken)
    {
        // A retry acquires everything again. Handing over now could let a Location reference log finish before
        // the retry discovers more ids for it.
        if (log.Status?.IsTerminal() != true)
        {
            return null;
        }

        // Before the status is saved, so that the tail waits for the reference logs this creates.
        if (referenceAccumulator.HasAny)
        {
            try
            {
                await _referenceResourceService.FetchAndPersistAsync(log, referenceAccumulator, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex,
                                 "Could not save the references discovered by failed log {LogId}",
                                 log.Id.SanitizeForLog());
                AddExecutionNotes(log,
                                  [$"[{DateTime.UtcNow}] The references discovered before the failure could not be " +
                                   "saved, so they will not be fetched. See application logs for details."]);
            }
        }

        var acquiredIds = (log.ResourceAcquiredIds ?? [])
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (acquiredIds.Count == 0)
        {
            return null;
        }

        try
        {
            await _resourceCache.WaitForDurableAsync(CacheKeysFor(log, acquiredIds), acquiredIds, cancellationToken);
            return acquiredIds;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex,
                             "The resources acquired by failed log {LogId} did not reach durable storage",
                             log.Id.SanitizeForLog());
            AddExecutionNotes(log,
                              [$"[{DateTime.UtcNow}] The resources acquired before the failure did not reach durable " +
                               "storage, so they are not recorded on this log. See application logs for details."]);
            return null;
        }
    }

    /// <summary>
    /// The cache keys that hold <paramref name="acquiredIds"/>, which are in the form <c>{ResourceType}/{id}</c>.
    /// </summary>
    private static List<string> CacheKeysFor(DataAcquisitionLogModel log,
                                             IEnumerable<string> acquiredIds) => acquiredIds
        .Select(acquiredId => acquiredId.Split('/')[0])
        .Where(resourceTypeName => !string.IsNullOrWhiteSpace(resourceTypeName))
        .Distinct(StringComparer.Ordinal)
        .Select(resourceTypeName => $"{log.CorrelationId}:{resourceTypeName}")
        .ToList();

    private static void AddExecutionNotes(DataAcquisitionLogModel log, IEnumerable<string> notes)
    {
        log.Notes ??= new List<string>();
        log.Notes.AddRange(notes);
    }

    /// <summary>
    /// The notes this execution added to <paramref name="log"/>, followed by <paramref name="outcomeNote"/>,
    /// or null when there are none.
    /// </summary>
    private static List<string>? WithExecutionNotes(DataAcquisitionLogModel log, string? outcomeNote)
    {
        var notes = new List<string>(log.Notes ?? []);
        if (outcomeNote != null)
        {
            notes.Add(outcomeNote);
        }

        return notes.Count > 0 ? notes : null;
    }

    /// <summary>
    /// The start of the note written when a FHIR request fails with an OperationOutcome. A repeat 401 is
    /// recognized by finding this prefix for 401 among the log's earlier notes, so the two must stay in step.
    /// </summary>
    private static string OutcomeNotePrefix(HttpStatusCode? statusCode) => $"OperationOutcome encountered (HTTP {statusCode})";

    /// <summary>
    /// Reschedules the log after the EHR throttled it and pushes the facility's other pending logs out the same way.
    /// </summary>
    private async Task RecordThrottleAsync(DataAcquisitionLogModel log,
                                           TooManyRequestsException ex,
                                           CancellationToken cancellationToken)
    {
        _logger.LogWarning(ex, "Throttled by 429 for facility {FacilityId}", log.FacilityId.Sanitize());

        log.RetryAttempts ??= 0;

        log.ExecutionDate = DateTime.UtcNow.Add(ex.RetryAfter);
        log.Status = RequestStatus.Failed; //Don't count this as a failure
        var newNote =
            $"[{DateTime.UtcNow}] Throttled (429): Retrying after {ex.RetryAfter.TotalSeconds}s. Attempt {log.RetryAttempts}.";

        await _dataAcquisitionLogManager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            RetryAttempts = log.RetryAttempts,
            ExecutionDate = log.ExecutionDate,
            Status = log.Status,
            NewNotes = WithExecutionNotes(log, newNote),
            CompletionDate = log.CompletionDate,
            CompletionTimeMilliseconds = log.CompletionTimeMilliseconds,
            TraceId = log.TraceId
        }, cancellationToken);

        await _dataAcquisitionLogManager.ThrottleFacilityAcquisitions(log.FacilityId, log.ExecutionDate.Value,
            cancellationToken);
    }

    /// <summary>
    /// Counts an unexpected exception as a retry. The caller rethrows so the worker can log it and run the tail check.
    /// </summary>
    private async Task RecordUnexpectedFailureAsync(DataAcquisitionLogModel log,
                                                    Exception ex,
                                                    FhirQueryConfigurationModel? fhirQueryConfiguration,
                                                    DiscoveredReferenceAccumulator referenceAccumulator,
                                                    CancellationToken cancellationToken)
    {
        _logger.LogError(ex, "PatientDataService.ExecuteLogRequest error");

        var maxRetryAttempts = fhirQueryConfiguration?.MaxRetries ?? DataAcquisitionLog.MaxRetryAttempts;

        log.RetryAttempts ??= 0;
        log.RetryAttempts++;

        string newNote;
        if (log.RetryAttempts >= maxRetryAttempts)
        {
            log.Status = RequestStatus.MaxRetriesReached;
            newNote =
                $"[{DateTime.UtcNow}] Error encountered. Maximum retry attempts reached ({maxRetryAttempts}). See application logs for details.";
        }
        else
        {
            log.Status = RequestStatus.Failed;
            newNote =
                $"[{DateTime.UtcNow}] Error encountered. Retrying. Attempt {log.RetryAttempts}. See application logs for details.";
        }

        var acquiredIds = await HandOverPartialResultsAsync(log, referenceAccumulator, cancellationToken);

        await _dataAcquisitionLogManager.UpdateAsync(new UpdateDataAcquisitionLogModel
        {
            Id = log.Id,
            RetryAttempts = log.RetryAttempts,
            ResourceAcquiredIds = acquiredIds,
            CompletionDate = log.CompletionDate,
            CompletionTimeMilliseconds = log.CompletionTimeMilliseconds,
            TraceId = log.TraceId,
            ExecutionDate = log.ExecutionDate,
            NewNotes = WithExecutionNotes(log, newNote),
            Status = log.Status,
        }, cancellationToken);
    }

    /// <summary>
    /// What one execution of a log's queries produced, before the terminal state is persisted.
    /// </summary>
    private sealed record AcquisitionResult(HashSet<string> ResourceIds,
                                            bool SkipFetch,
                                            bool IsReferenceLog,
                                            int PendingReferenceIdsAdded);

    private static string TEMPORARYPatientIdPart(string fullPatientUrl)
    {
        var separatedPatientUrl = fullPatientUrl.Split('/');
        var patientIdPart = string.Join("/", separatedPatientUrl.Skip(Math.Max(0, separatedPatientUrl.Length - 2)));
        return patientIdPart;
    }

    private static bool IsValidHex(string s)
    {
        foreach (char c in s)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
        }

        return true;
    }
}

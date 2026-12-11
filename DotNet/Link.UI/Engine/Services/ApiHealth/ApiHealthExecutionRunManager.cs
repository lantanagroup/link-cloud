using System.Collections.Concurrent;
using System.Text.Json;
using Automation.UI.Models.ApiHealth;
using Automation.UI.Services.ApiHealth.Seeding;
using Automation.UI.Services.ApiHealth.TestSuites;
using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Shared.Application.Models;
using Automation.UI.Services.TestRail;

namespace Automation.UI.Services.ApiHealth;

public sealed class ApiHealthExecutionRunManager(
    ApiEndpointRegistry registry,
    IApiHealthSeedOrchestrator seedOrchestrator,
    IApiHealthSeedContextAccessor seedContext,
    IApiHealthRunStore store,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ITestRailPublisher testRailPublisher,
    ILogger<ApiHealthExecutionRunManager> logger) : IApiHealthExecutionRunManager
{
    private const string SanitizedInternalError = "An internal error occurred processing this run.";
    private static readonly TimeSpan CompletedRunRetention = TimeSpan.FromHours(6);
    private const int MaxCompletedRunsToRetain = 200;
    private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private readonly ConcurrentDictionary<Guid, RunState> _runs = new();
    private readonly object _sync = new();
    private Guid? _activeRunId;

    public async Task<Guid> StartServiceAsync(string serviceName)
    {
        lock (_sync)
        {
            if (_activeRunId is Guid activeId
                && _runs.TryGetValue(activeId, out var active)
                && !active.Completed)
                return activeId;
        }

        var run = new RunState
        {
            RunId = Guid.NewGuid(),
            Scope = "Service",
            ServiceName = serviceName,
            StartedAt = DateTimeOffset.UtcNow
        };

        _runs[run.RunId] = run;
        lock (_sync)
            _activeRunId = run.RunId;

        await store.SaveServiceRunStateAsync(run.RunId, "Single", [serviceName], run.StartedAt);

        await PersistExecutionStatusAsync(run, "Starting", "Preparing run");

        PruneCompletedRuns();

        run.ExecutionTask = Task.Run(() => ExecuteServiceRunAsync(run));
        await Task.Yield();
        return run.RunId;
    }

    public async Task<Guid> StartAllAsync(bool publishToTestRail = true)
    {
        lock (_sync)
        {
            if (_activeRunId is Guid activeId
                && _runs.TryGetValue(activeId, out var active)
                && !active.Completed)
                return activeId;
        }

        var run = new RunState
        {
            RunId = Guid.NewGuid(),
            Scope = "All",
            StartedAt = DateTimeOffset.UtcNow,
            PublishToTestRail = publishToTestRail
        };

        _runs[run.RunId] = run;
        lock (_sync)
            _activeRunId = run.RunId;

        var serviceNames = registry.GetAll()
            .Where(e => !e.IsInformational)
            .Select(e => e.ServiceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        await store.SaveServiceRunStateAsync(run.RunId, "All", serviceNames, run.StartedAt);

        await PersistExecutionStatusAsync(run, "Starting", "Preparing run");

        PruneCompletedRuns();

        run.ExecutionTask = Task.Run(() => ExecuteAllRunAsync(run));
        await Task.Yield();
        return run.RunId;
    }

    public ApiHealthActiveRunInfo? GetActiveRun()
    {
        lock (_sync)
        {
            if (_activeRunId is not Guid activeId)
                return null;

            if (!_runs.TryGetValue(activeId, out var run) || run.Completed)
                return null;

            return new ApiHealthActiveRunInfo
            {
                RunId = run.RunId,
                Scope = run.Scope,
                ServiceName = run.ServiceName,
                StartedAt = run.StartedAt,
                IsAttachable = true
            };
        }
    }

    public async Task<ApiHealthActiveRunInfo?> GetActiveRunAsync(CancellationToken ct = default)
    {
        var local = GetActiveRun();
        if (local != null)
        {
            var localStatus = await store.GetExecutionRunStatusAsync(local.RunId, ct);
            if (localStatus == null)
                return local;

            return new ApiHealthActiveRunInfo
            {
                RunId = localStatus.RunId,
                Scope = localStatus.Scope,
                ServiceName = localStatus.ServiceName,
                StartedAt = localStatus.StartedAt,
                Phase = localStatus.Phase,
                Message = localStatus.Message,
                IsError = localStatus.IsError,
                IsAttachable = true
            };
        }

        var activeStatus = await store.GetActiveExecutionRunStatusAsync(ct);
        if (activeStatus == null)
            return null;

        return new ApiHealthActiveRunInfo
        {
            RunId = activeStatus.RunId,
            Scope = activeStatus.Scope,
            ServiceName = activeStatus.ServiceName,
            StartedAt = activeStatus.StartedAt,
            Phase = activeStatus.Phase,
            Message = activeStatus.Message,
            IsError = activeStatus.IsError,
            IsAttachable = TryGetRun(activeStatus.RunId, out _)
        };
    }

    public bool TryGetRun(Guid runId, out ApiHealthRunInfo runInfo)
    {
        if (!_runs.TryGetValue(runId, out var run))
        {
            runInfo = default;
            return false;
        }

        runInfo = new ApiHealthRunInfo
        {
            RunId = run.RunId,
            Scope = run.Scope,
            ServiceName = run.ServiceName,
            Completed = run.Completed,
            Failed = run.Failed,
            Error = run.Error,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt
        };
        return true;
    }

    public IReadOnlyList<ApiHealthStoredEvent> GetEventsSince(Guid runId, long afterSequence)
    {
        if (!_runs.TryGetValue(runId, out var run))
            return [];

        lock (run.Sync)
        {
            return run.Events
                .Where(e => e.Sequence > afterSequence)
                .Select(e => new ApiHealthStoredEvent
                {
                    Sequence = e.Sequence,
                    EventName = e.EventName,
                    Data = e.Data
                })
                .ToList();
        }
    }

    private async Task ExecuteServiceRunAsync(RunState run)
    {
        try
        {
            var serviceName = run.ServiceName ?? string.Empty;
            await AddPhaseAsync(run, "Planning", "Building execution plan");

            var suites = registry.GetSuitesForService(serviceName);
            var requirements = suites.SelectMany(s => s.GetSeedRequirements()).Distinct().ToList();

            await AddPhaseAsync(run, "Seeding", "Preparing test-owned data");
            var seedSession = await seedOrchestrator.BeginServiceAsync(serviceName, requirements, run.RunId, CancellationToken.None);

            if (!seedSession.Success)
            {
                var error = seedSession.Error;
                await AddPhaseAsync(run, "Failed", error, isError: true, seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);
                await CompleteAsync(run, failed: true, error);
                return;
            }

            await AddPhaseAsync(run, "Seeding", "Seed ready", seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);

            await AddPhaseAsync(run, "Testing", "Executing tests");
            var abortedBySeedCancellation = false;
            var suitesPassed = true;
            try
            {
                var serviceInformationByService = new Dictionary<string, ServiceInformation>(StringComparer.OrdinalIgnoreCase);

                foreach (var suite in suites)
                {
                    if (await seedOrchestrator.IsSeedRunCancelledAsync(seedSession, CancellationToken.None))
                    {
                        abortedBySeedCancellation = true;
                        break;
                    }

                    seedContext.Current = seedSession;
                    try
                    {
                        if (!await RunSuiteAsync(run, suite, serviceInformationByService))
                            suitesPassed = false;
                    }
                    catch
                    {
                        suitesPassed = false;
                        throw;
                    }

                    if (await seedOrchestrator.IsSeedRunCancelledAsync(seedSession, CancellationToken.None))
                    {
                        abortedBySeedCancellation = true;
                        break;
                    }
                }
            }
            finally
            {
                if (suitesPassed && !abortedBySeedCancellation)
                {
                    await AddPhaseAsync(run, "Cleanup", "Cleaning up seed data");
                    await seedOrchestrator.EndAsync(seedSession, CancellationToken.None);
                }
                else
                {
                    await AddPhaseAsync(run, "Cleanup", "Seed facility kept because this API Health run did not succeed.");
                }
            }

            if (abortedBySeedCancellation)
            {
                const string cancellationMessage = "ApiHealthScenario seed run was cancelled. Aborting API Health run.";
                await AddPhaseAsync(run, "Failed", cancellationMessage, isError: true, seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);
                await CompleteAsync(run, failed: true, cancellationMessage, cancelled: true);
                return;
            }

            await AddPhaseAsync(run, "Done", "Service run complete");
            await CompleteAsync(run, failed: false, null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "API Health service run failed unexpectedly. RunId={RunId}", run.RunId);
            await AddPhaseAsync(run, "Failed", SanitizedInternalError, isError: true);
            await CompleteAsync(run, failed: true, SanitizedInternalError);
        }
    }

    private async Task ExecuteAllRunAsync(RunState run)
    {
        try
        {
            await AddPhaseAsync(run, "Planning", "Building execution plan");

            var suites = registry.GetAllSuites();
            var requirements = suites.SelectMany(s => s.GetSeedRequirements()).Distinct().ToList();

            await AddPhaseAsync(run, "Seeding", "Preparing test-owned data");
            var seedSession = await seedOrchestrator.BeginAllAsync(requirements, run.RunId, CancellationToken.None);

            if (!seedSession.Success)
            {
                var error = seedSession.Error;
                await AddPhaseAsync(run, "Failed", error, isError: true, seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);
                await CompleteAsync(run, failed: true, error);
                return;
            }

            await AddPhaseAsync(run, "Seeding", "Seed ready", seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);

            await AddPhaseAsync(run, "Testing", "Executing tests");
            var abortedBySeedCancellation = false;
            var suitesPassed = true;
            try
            {
                var serviceInformationByService = new Dictionary<string, ServiceInformation>(StringComparer.OrdinalIgnoreCase);

                foreach (var suite in suites)
                {
                    if (await seedOrchestrator.IsSeedRunCancelledAsync(seedSession, CancellationToken.None))
                    {
                        abortedBySeedCancellation = true;
                        break;
                    }

                    seedContext.Current = seedSession;
                    try
                    {
                        if (!await RunSuiteAsync(run, suite, serviceInformationByService))
                            suitesPassed = false;
                    }
                    catch
                    {
                        suitesPassed = false;
                        throw;
                    }

                    if (await seedOrchestrator.IsSeedRunCancelledAsync(seedSession, CancellationToken.None))
                    {
                        abortedBySeedCancellation = true;
                        break;
                    }
                }
            }
            finally
            {
                if (suitesPassed && !abortedBySeedCancellation)
                {
                    await AddPhaseAsync(run, "Cleanup", "Cleaning up seed data");
                    await seedOrchestrator.EndAsync(seedSession, CancellationToken.None);
                }
                else
                {
                    await AddPhaseAsync(run, "Cleanup", "Seed facility kept because this API Health run did not succeed.");
                }
            }

            if (abortedBySeedCancellation)
            {
                const string cancellationMessage = "ApiHealthScenario seed run was cancelled. Aborting API Health run.";
                await AddPhaseAsync(run, "Failed", cancellationMessage, isError: true, seedRunId: seedSession.SeedRunId, seedRunName: seedSession.SeedRunName);
                await CompleteAsync(run, failed: true, cancellationMessage, cancelled: true);
                return;
            }

            await AddPhaseAsync(run, "Done", "Run all complete");
            await CompleteAsync(run, failed: false, null);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "API Health run-all failed unexpectedly. RunId={RunId}", run.RunId);
            await AddPhaseAsync(run, "Failed", SanitizedInternalError, isError: true);
            await CompleteAsync(run, failed: true, SanitizedInternalError);
        }
    }

    private async Task EnsureHostServiceInformationAsync(
    string suiteServiceName,
    IDictionary<string, ServiceInformation> serviceInformationByService)
    {
        var metadataServiceName = GetMetadataServiceName(suiteServiceName);

        if (string.Equals(
                metadataServiceName,
                suiteServiceName,
                StringComparison.OrdinalIgnoreCase)
            || serviceInformationByService.ContainsKey(metadataServiceName))
        {
            return;
        }

        var serviceInfo = await FetchHostServiceInformationAsync(
            metadataServiceName,
            CancellationToken.None);

        if (serviceInfo != null)
            serviceInformationByService[metadataServiceName] = serviceInfo;
    }

    private async Task<ServiceInformation?> FetchHostServiceInformationAsync(
    string serviceName,
    CancellationToken ct)
    {
        string? baseUrl;
        string relativePath;

        if (string.Equals(
            serviceName,
            ApiEndPointLibrary.ServiceNames.Tenant,
            StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = configuration["ServiceRegistry:TenantService:TenantServiceUrl"];
            relativePath = "/api/facility/info";
        }
        else if (string.Equals(
            serviceName,
            ApiEndPointLibrary.ServiceNames.AdminBff,
            StringComparison.OrdinalIgnoreCase))
        {
            baseUrl = configuration["ServiceRegistry:AdminBffServiceUrl"];
            relativePath = "/api/info";
        }
        else
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            logger.LogWarning(
                "Unable to resolve Service Info for {ServiceName} because its service URL is not configured.",
                serviceName);

            return null;
        }

        baseUrl = baseUrl.TrimEnd('/');

        if (baseUrl.EndsWith("/api", StringComparison.OrdinalIgnoreCase) 
            && relativePath.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            relativePath = relativePath[4..];
        }

        try
        {
            var client = httpClientFactory.CreateClient("ApiHealthTest");

            using var response = await client.GetAsync(
                $"{baseUrl}{relativePath}",
                ct);

            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Unable to resolve Service Info for {ServiceName}. HTTP {StatusCode}.",
                    serviceName,
                    (int)response.StatusCode);

                return null;
            }

            var responseBody = await response.Content.ReadAsStringAsync(ct);

            return DeserializeServiceInformation(
                responseBody,
                serviceName);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Unable to resolve Service Info for {ServiceName}.",
                serviceName);

            return null;
        }
    }

    private async Task<bool> RunSuiteAsync(RunState run, IServiceTestSuite suite, IDictionary<string, ServiceInformation> serviceInformationByService)
    {
        await EnsureHostServiceInformationAsync(suite.ServiceName, serviceInformationByService);

        IReadOnlyList<ApiTestRunResult> results;
        try
        {
            results = await suite.ExecuteAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Test suite {ServiceName} failed unexpectedly.", suite.ServiceName);
            results =
            [
                new ApiTestRunResult
                {
                    EndpointKey = $"{suite.ServiceName}::SuiteError",
                    ServiceName = suite.ServiceName,
                    EndpointName = "Suite Error",
                    Passed = false,
                    ErrorMessage = SanitizedInternalError,
                    ExecutedAt = DateTimeOffset.UtcNow
                }
            ];
        }

        var informationalKeys = suite.GetEndpointDefinitions()
            .Where(d => d.IsInformational)
            .Select(d => d.Key)
            .ToHashSet();

        var serviceInfo = GetServiceInformation(results, suite.ServiceName);

        if (serviceInfo != null)
        {
            serviceInformationByService[suite.ServiceName] = serviceInfo;
        }
        else
        {
            var metadataServiceName = GetMetadataServiceName(suite.ServiceName);

            serviceInformationByService.TryGetValue(
                metadataServiceName,
                out serviceInfo);
        }

        var commit = GetCommit(serviceInfo);

        foreach (var result in results)
        {
            result.RunId = run.RunId;
            result.Commit = commit;
            result.Build = NullIfWhiteSpace(serviceInfo?.Build);
            result.Version = NullIfWhiteSpace(serviceInfo?.Version);
            result.ProductVersion = NullIfWhiteSpace(serviceInfo?.ProductVersion);
        }

        await store.SaveRunResultsAsync(
            results,
            string.Equals(run.Scope, "All", StringComparison.OrdinalIgnoreCase) ? "All" : "Single",
            run.StartedAt,
            CancellationToken.None);

        foreach (var result in results.Where(r => !informationalKeys.Contains(r.EndpointKey)))
        {
            var json = JsonSerializer.Serialize(result, _jsonOptions);
            AddEvent(run, "result", json);
        }

        return SuiteChecksPassed(results, informationalKeys);
    }

    /// <summary>
    /// A skipped step is neither a pass nor a failure. Informational steps do not decide cleanup.
    /// </summary>
    internal static bool SuiteChecksPassed(
        IEnumerable<ApiTestRunResult> results,
        IReadOnlySet<string> informationalKeys) =>
        results.All(result =>
            informationalKeys.Contains(result.EndpointKey) || result.Skipped || result.Passed);

    private static string GetMetadataServiceName(string suiteServiceName)
    {
        if (string.Equals(
            suiteServiceName,
            ApiEndPointLibrary.ServiceNames.AdminBffAuth,
            StringComparison.OrdinalIgnoreCase))
        {
            return ApiEndPointLibrary.ServiceNames.AdminBff;
        }

        if (string.Equals(
            suiteServiceName,
            ApiEndPointLibrary.ServiceNames.Dmrp,
            StringComparison.OrdinalIgnoreCase))
        {
            return ApiEndPointLibrary.ServiceNames.Tenant;
        }

        return suiteServiceName;
    }

    private ServiceInformation? GetServiceInformation(
    IReadOnlyList<ApiTestRunResult> results,
    string serviceName)
    {
        var serviceInfoResult = results.FirstOrDefault(result =>
            string.Equals(
                result.EndpointName,
                ApiEndPointLibrary.ServiceInfoGet200,
                StringComparison.Ordinal)
            && result.Passed);

        if (serviceInfoResult == null)
            return null;

        return DeserializeServiceInformation(
            serviceInfoResult.ResponseBody,
            serviceName);
    }

    private ServiceInformation? DeserializeServiceInformation(
        string? responseBody,
        string serviceName)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            logger.LogWarning(
                "Service Info response for {ServiceName} was empty.",
                serviceName);

            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(responseBody);

            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return document.RootElement.Deserialize<ServiceInformation>(
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
            }

            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                var first = document.RootElement
                    .EnumerateArray()
                    .FirstOrDefault();

                if (first.ValueKind == JsonValueKind.Undefined)
                    return null;

                return first.Deserialize<ServiceInformation>(
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
            }

            logger.LogWarning(
                "Service Info response for {ServiceName} was neither an object nor an array.",
                serviceName);

            return null;
        }
        catch (JsonException ex)
        {
            logger.LogWarning(
                ex,
                "Service Info response for {ServiceName} could not be parsed.",
                serviceName);

            return null;
        }
    }

    private static string? NullIfWhiteSpace(string? value) =>
    string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? GetCommit(ServiceInformation? serviceInfo)
    {
        return NullIfWhiteSpace(serviceInfo?.Commit);
    }

    private Task AddPhaseAsync(RunState run, string phase, string message, bool isError = false, Guid? seedRunId = null, string? seedRunName = null)
    {
        if (seedRunId.HasValue)
            run.SeedRunId = seedRunId;

        if (!string.IsNullOrWhiteSpace(seedRunName))
            run.SeedRunName = seedRunName;

        var payload = JsonSerializer.Serialize(new
        {
            phase,
            scope = run.Scope,
            serviceName = run.ServiceName,
            message,
            isError,
            seedRunId,
            seedRunName,
            at = DateTimeOffset.UtcNow
        }, _jsonOptions);

        AddEvent(run, "phase", payload);
        return PersistExecutionStatusAsync(run, phase, message, isError);
    }

    private void AddDone(RunState run) => AddEvent(run, "done", "{}");

    private void AddEvent(RunState run, string eventName, string data)
    {
        lock (run.Sync)
        {
            run.Sequence++;
            run.Events.Add(new StoredEvent
            {
                Sequence = run.Sequence,
                EventName = eventName,
                Data = data
            });

            if (run.Events.Count > 5000)
                run.Events.RemoveAt(0);
        }
    }

    private async Task CompleteAsync(RunState run, bool failed, string? error, bool cancelled = false)
    {
        run.Completed = true;
        run.Failed = failed;
        run.Error = error;
        var finishedAt = DateTimeOffset.UtcNow;
        run.FinishedAt = finishedAt;

        lock (_sync)
        {
            if (_activeRunId == run.RunId)
                _activeRunId = null;
        }

        try
        {
            await store.CompleteExecutionRunAsync(run.RunId, failed, error, finishedAt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to persist completion status for API Health run {RunId}.", run.RunId);
        }

        // The stream's done event is the run finishing, not TestRail accepting the results.
        AddDone(run);

        IReadOnlyList<TestRailRunReference> published = [];
        try
        {
            published = await testRailPublisher.PublishApiHealthRunAsync(new ApiHealthTestRailPublishRequest
            {
                RunId = run.RunId,
                Scope = run.Scope,
                ServiceName = run.ServiceName,
                Failed = failed,
                Cancelled = cancelled,
                Error = error,
                StartedAt = run.StartedAt,
                FinishedAt = finishedAt,
                PublishToTestRail = run.PublishToTestRail
            });
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "TestRail publish failed for API Health run {RunId}.", run.RunId);
        }

        if (published.Count > 0)
        {
            try
            {
                await store.SetExecutionTestRailRunsAsync(run.RunId, published);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to persist the TestRail run link for API Health run {RunId}.", run.RunId);
            }
        }

        PruneCompletedRuns();
    }

    private async Task PersistExecutionStatusAsync(RunState run, string phase, string message, bool isError = false)
    {
        try
        {
            await store.UpsertExecutionRunStatusAsync(new ApiHealthExecutionRunStatus
            {
                RunId = run.RunId,
                SeedRunId = run.SeedRunId,
                SeedRunName = run.SeedRunName,
                Scope = run.Scope,
                ServiceName = run.ServiceName,
                StartedAt = run.StartedAt,
                Phase = phase,
                Message = message,
                IsError = isError,
                IsCompleted = run.Completed,
                Failed = run.Failed,
                Error = run.Error,
                FinishedAt = run.FinishedAt,
                PublishToTestRail = run.PublishToTestRail
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to persist API Health run status for run {RunId}.", run.RunId);
        }
    }

    private void PruneCompletedRuns()
    {
        Guid? activeRunId;
        lock (_sync)
            activeRunId = _activeRunId;

        var now = DateTimeOffset.UtcNow;
        var completedRuns = _runs
            .Where(kvp => kvp.Value.Completed)
            .Select(kvp => new
            {
                RunId = kvp.Key,
                FinishedAt = kvp.Value.FinishedAt ?? DateTimeOffset.MinValue
            })
            .OrderBy(x => x.FinishedAt)
            .ToList();

        if (completedRuns.Count == 0)
            return;

        var runsToRemove = new HashSet<Guid>();

        foreach (var run in completedRuns)
        {
            if (run.RunId == activeRunId)
                continue;

            if (now - run.FinishedAt > CompletedRunRetention)
                runsToRemove.Add(run.RunId);
        }

        var excessCount = completedRuns.Count - MaxCompletedRunsToRetain;
        if (excessCount > 0)
        {
            foreach (var run in completedRuns.Take(excessCount))
            {
                if (run.RunId == activeRunId)
                    continue;

                runsToRemove.Add(run.RunId);
            }
        }

        foreach (var runId in runsToRemove)
            _runs.TryRemove(runId, out _);
    }

    private sealed class RunState
    {
        public Guid RunId { get; init; }
        public Guid? SeedRunId { get; set; }
        public string? SeedRunName { get; set; }
        public string Scope { get; init; } = string.Empty;
        public string? ServiceName { get; init; }
        public DateTimeOffset StartedAt { get; init; }
        public DateTimeOffset? FinishedAt { get; set; }
        public bool Completed { get; set; }
        public bool Failed { get; set; }
        public string? Error { get; set; }
        /// <summary>False when the start request said this run must not publish to TestRail.</summary>
        public bool PublishToTestRail { get; init; } = true;
        public long Sequence { get; set; }
        public object Sync { get; } = new();
        public List<StoredEvent> Events { get; } = [];
        public Task ExecutionTask { get; set; } = Task.CompletedTask;
    }

    private sealed class StoredEvent
    {
        public long Sequence { get; init; }
        public string EventName { get; init; } = string.Empty;
        public string Data { get; init; } = "{}";
    }
}

public sealed class ApiHealthStoredEvent
{
    public long Sequence { get; init; }
    public string EventName { get; init; } = string.Empty;
    public string Data { get; init; } = "{}";
}

public sealed class ApiHealthActiveRunInfo
{
    public Guid RunId { get; init; }
    public string Scope { get; init; } = string.Empty;
    public string? ServiceName { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public string? Phase { get; init; }
    public string? Message { get; init; }
    public bool IsError { get; init; }
    public bool IsAttachable { get; init; }
}

public sealed class ApiHealthRunInfo
{
    public Guid RunId { get; init; }
    public string Scope { get; init; } = string.Empty;
    public string? ServiceName { get; init; }
    public bool Completed { get; init; }
    public bool Failed { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
}

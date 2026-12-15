using System.Text.Json;
using System.Text.Json.Nodes;
using Automation.UI.Models;
using Automation.UI.Services.Persistence;
using Automation.UI.Services.TestRail;
using LantanaGroup.Automation.Diagnostics;
using Link.UI.Services;
using LantanaGroup.Automation;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Collections.Concurrent;

namespace Automation.UI.Services;

public class AutomationRunManager : IAutomationRunManager
{
    private readonly IHubContext<RunHub> _hub;
    private readonly AutomationConfig _automationConfig;
    private readonly ILogger<AutomationRunManager> _logger;
    private readonly IServiceProvider _hostServices;
    private readonly RunSnapshotOrchestrator _orchestrator;
    private readonly ISnapshotStore _snapshotStore;
    private readonly QueryPlanTemplateResolver _queryPlanResolver;
    private readonly NormalizationSuiteResolver _normalizationSuiteResolver;
    private readonly OrganizationResourceMapTemplateResolver _organizationResourceMapResolver;
    private readonly DashboardStatsAggregator _dashboardAggregator;
    private readonly RunExecutor _runExecutor;
    private readonly ILivePatientEventInjector _liveInjector;
    private readonly IPatientConfigurationStore _patientConfigurationStore;
    private readonly IMeasureTemplateStore _measureTemplateStore;
    private readonly IFacilityTemplateStore _facilityTemplateStore;
    private readonly ITestRailPublisher _testRailPublisher;
    private readonly TestRailRunLinkRecorder _testRailRunLinks;
    private readonly bool _numericOnlyFacilityId;
    private readonly EhrSystemCatalog _ehrCatalog;
    private readonly ConcurrentDictionary<Guid, MutableRunState> _runs = new();
    private readonly SemaphoreSlim _organizationIdGate = new(1, 1);
    private readonly SemaphoreSlim _parallelRunGate = new(1, 1);

    public AutomationRunManager(
        IHubContext<RunHub> hub,
        IOptions<AutomationConfig> automationConfig,
        ILogger<AutomationRunManager> logger,
        IServiceProvider hostServices,
        IConfiguration configuration,
        RunSnapshotOrchestrator orchestrator,
        ISnapshotStore snapshotStore,
        IQueryPlanTemplateStore queryPlanTemplateStore,
        INormalizationStore normalizationStore,
        IOrganizationResourceMapTemplateStore organizationResourceMapTemplateStore,
        ImportedBundleExecutionResolver importedBundleResolver,
        LantanaGroup.Automation.Generation.IGeneratedPatientTemplateCache generatedTemplateCache,
        GeneratedTemplateCacheVersionStore generatedTemplateVersionStore,
        ILivePatientEventInjector liveInjector,
        IPatientConfigurationStore patientConfigurationStore,
        IMeasureTemplateStore measureTemplateStore,
        IFacilityTemplateStore facilityTemplateStore,
        ITestRailPublisher testRailPublisher,
        IOptions<FacilityIdFormatSettings> facilityIdSettings,
        EhrSystemCatalog ehrCatalog)
    {
        _hub = hub;
        _automationConfig = automationConfig.Value;
        _logger = logger;
        _hostServices = hostServices;
        _orchestrator = orchestrator;
        _snapshotStore = snapshotStore;
        _queryPlanResolver = new QueryPlanTemplateResolver(queryPlanTemplateStore);
        _normalizationSuiteResolver = new NormalizationSuiteResolver(normalizationStore);
        _organizationResourceMapResolver = new OrganizationResourceMapTemplateResolver(organizationResourceMapTemplateStore);
        _dashboardAggregator = new DashboardStatsAggregator(snapshotStore);
        _liveInjector = liveInjector;
        _patientConfigurationStore = patientConfigurationStore;
        _measureTemplateStore = measureTemplateStore;
        _facilityTemplateStore = facilityTemplateStore;
        _testRailPublisher = testRailPublisher;
        // Tenant copies this flag into a singleton at startup. Read it the same way
        // so a run does not disagree with the check Tenant will apply.
        _numericOnlyFacilityId = facilityIdSettings.Value.NumericOnlyFacilityId;
        _ehrCatalog = ehrCatalog;
        _runExecutor = new RunExecutor(
            _automationConfig,
            _hostServices,
            _snapshotStore,
            _orchestrator,
            _queryPlanResolver,
            _normalizationSuiteResolver,
            _organizationResourceMapResolver,
            importedBundleResolver,
            generatedTemplateCache,
            generatedTemplateVersionStore,
            configuration,
            _logger,
            liveInjector);
        _testRailRunLinks = new TestRailRunLinkRecorder(_hub, _logger, _snapshotStore);
    }

    public async Task<Guid> StartAsync(StartScenarioRequest request, CancellationToken cancellationToken = default)
    {
        var runId = Guid.NewGuid();
        var resolved = StartScenarioRequestResolver.Resolve(request);
        resolved = await EhrSystemRunSelector.ApplyAsync(
            resolved, request, _ehrCatalog, _facilityTemplateStore, cancellationToken);
        resolved = await FacilityTemplateRunBinder.ApplyAsync(resolved, _facilityTemplateStore, cancellationToken);
        resolved = await MeasureTemplateRunBinder.AttachBundlesAsync(resolved, _measureTemplateStore, cancellationToken);
        var options = await PatientConfigurationHydrator.HydrateAsync(
            resolved,
            _patientConfigurationStore,
            cancellationToken);
        var runNameOverride = string.IsNullOrWhiteSpace(request.ScenarioName) ? null : request.ScenarioName.Trim();
        var initiator = await ResolveInitiatorAsync(cancellationToken);
        MutableRunState state;
        await _parallelRunGate.WaitAsync(cancellationToken);
        try
        {
            if (ParallelRunSafety.BlocksMetricsStart(
                    options.IsMetricsRun,
                    await AnotherMetricsRunIsOngoingAsync(cancellationToken)))
            {
                throw new InvalidOperationException(ParallelRunSafety.MetricsRunBlockedMessage);
            }

            if (_numericOnlyFacilityId)
                await _organizationIdGate.WaitAsync(cancellationToken);
            try
            {
                var taken = _numericOnlyFacilityId
                    ? await TakenOrganizationIdsAsync(cancellationToken)
                    : new HashSet<string>(StringComparer.Ordinal);
                var organizationId = RunOrganizationIdAllocator.Choose(
                    _numericOnlyFacilityId,
                    runId,
                    taken);
                options = options with { NhsnOrganizationId = organizationId };
                StampRunOrganizationId(request, organizationId);
                StampEhrSystem(request, options.EhrSystemName);

                state = new MutableRunState(runId, request.ScenarioId, request.Scenario, options, runNameOverride, request.RunConfigurationJson)
                {
                    FacilityId = organizationId,
                    Initiator = initiator
                };
                _runs[runId] = state;

                // Persist before releasing the gate so the next numeric-only start,
                // including one in another process, sees this id as ongoing.
                await PersistRunInputAsync(runId, request);
                await PersistRunSummaryAsync(state);
            }
            finally
            {
                if (_numericOnlyFacilityId)
                    _organizationIdGate.Release();
            }
        }
        finally
        {
            _parallelRunGate.Release();
        }

        state.ExecutionTask = Task.Run(async () =>
        {
            // The run outlives this request: every service call it makes uses the system token and
            // names the user who started it, never the request's cookie.
            using var callScope = BackgroundServiceCallScope.Begin(state.Initiator);
            try
            {
                var output = new RunAutomationOutput(message => WriteLog(state, message));
                var callbacks = new RunExecutor.ExecutorCallbacks(
                    Output: output,
                    BroadcastStatus: () => BroadcastStatus(state),
                    PersistRunSummary: () => PersistRunSummaryAsync(state),
                    PersistOwnership: () => PersistOwnershipAsync(state));

                await _runExecutor.ExecuteAsync(state, callbacks, state.RunCancellation.Token);
            }
            catch (OperationCanceledException) when (state.CancelRequested)
            {
                _logger.LogInformation("Run {RunId} execution cancelled.", state.RunId);
            }
            catch (Exception ex)
            {
                if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                {
                    _logger.LogInformation("Run {RunId} threw after cancellation: {Message}", state.RunId, ex.Message);
                }
                else
                {
                    _logger.LogError(ex, "Unhandled exception in run {RunId}", state.RunId);
                    state.Status = AutomationRunStatus.Failed;
                    state.Error = ex.Message;
                    state.FinishedAt = DateTimeOffset.UtcNow;
                    await BroadcastStatus(state);
                }
            }
            finally
            {
                // Terminal status is broadcast before the executor writes its last lines
                // ("Run completed successfully", failure text, quiesce). Publish after
                // those writes so TestRail gets the same log the run page shows.
                await TryPublishToTestRailAsync(state);
            }
        }, CancellationToken.None);

        return runId;
    }

    /// <summary>
    /// True when a Metrics run is still in this process, or still marked active in
    /// the store. The check runs under <see cref="_parallelRunGate"/> so two starts
    /// cannot both pass it.
    /// </summary>
    private async Task<bool> AnotherMetricsRunIsOngoingAsync(CancellationToken cancellationToken)
    {
        foreach (var state in _runs.Values)
        {
            lock (state.Sync)
            {
                if (state.Options.IsMetricsRun && !state.Status.IsTerminal())
                    return true;
            }
        }

        var active = await _snapshotStore.GetActiveRunsAsync(cancellationToken);
        return active.Any(run => run.IsActive && run.IsMetricsRun);
    }

    private async Task<AutomationRunInitiator> ResolveInitiatorAsync(CancellationToken cancellationToken)
    {
        // A batch start that has left the launching request (the queue, or a
        // start after restart) names the user stored on the batch. The request
        // cookie is not available on that path, and a bearer token is not a user.
        if (LaunchedRunInitiator.Current is { } launched)
            return launched;

        var userService = _hostServices.GetService<IAdminBffUserService>();
        if (userService is null)
            return AutomationRunInitiator.System;
        try
        {
            return AutomationRunInitiator.FromUser(await userService.GetCurrentUserAsync(cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "The signed-in user could not be read. The run is recorded as started by the system.");
            return AutomationRunInitiator.System;
        }
    }

    private async Task<HashSet<string>> TakenOrganizationIdsAsync(CancellationToken cancellationToken)
    {
        var ongoing = new List<(string? FacilityId, string? OrganizationId, bool Ongoing)>();
        foreach (var state in _runs.Values)
        {
            lock (state.Sync)
            {
                ongoing.Add((state.FacilityId, state.Options.NhsnOrganizationId, !state.Status.IsTerminal()));
            }
        }

        foreach (var facilityId in await _snapshotStore.GetOngoingFacilityIdsAsync(cancellationToken))
            ongoing.Add((facilityId, null, true));

        var taken = RunOrganizationIdAllocator.CollectInUse(ongoing);

        // Create still rejects a soft-deleted row, and the default list hides those.
        // CheckFacilityExistsAsync is not this check: it reports 200 without calling
        // Tenant when CheckIfTenantExists is off.
        using var scope = _hostServices.CreateScope();
        var facilityClient = scope.ServiceProvider.GetRequiredService<IFacilityServiceClient>();
        var response = await facilityClient.GetFacilityListAsync(
            includeDeleted: true,
            cancellationToken: cancellationToken);
        var existing = RunCleanupHelper.RequireFacilityList(response);
        return RunOrganizationIdAllocator.WithExistingFacilities(taken, existing.Keys);
    }

    /// <summary>
    /// Records this run's organization id on the input snapshot. The value is the
    /// id allocated for the run. A scenario cannot supply a different one.
    /// </summary>
    private static void StampRunOrganizationId(StartScenarioRequest request, string organizationId)
    {
        JsonObject obj;
        if (string.IsNullOrWhiteSpace(request.RunConfigurationJson))
        {
            obj = new JsonObject();
        }
        else
        {
            try
            {
                if (JsonNode.Parse(request.RunConfigurationJson) is not JsonObject parsed)
                    return;
                obj = parsed;
            }
            catch (JsonException)
            {
                return;
            }
        }

        obj["nhsnOrganizationId"] = organizationId;
        request.RunConfigurationJson = obj.ToJsonString();
    }

    /// <summary>Records the named EHR on the input snapshot. The run document stores the same name.</summary>
    private static void StampEhrSystem(StartScenarioRequest request, string? ehrSystem)
    {
        if (string.IsNullOrWhiteSpace(ehrSystem))
            return;

        JsonObject obj;
        if (string.IsNullOrWhiteSpace(request.RunConfigurationJson))
        {
            obj = new JsonObject();
        }
        else
        {
            try
            {
                if (JsonNode.Parse(request.RunConfigurationJson) is not JsonObject parsed)
                    return;
                obj = parsed;
            }
            catch (JsonException)
            {
                return;
            }
        }

        obj["ehrSystem"] = ehrSystem;
        request.RunConfigurationJson = obj.ToJsonString();
    }

    private async Task PersistRunInputAsync(Guid runId, StartScenarioRequest request)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            var bundleIds = request.ImportedPatientBundles
                ?.Where(b => b.UploadedBundleId.HasValue)
                .Select(b => b.UploadedBundleId!.Value)
                .Distinct()
                .ToList() ?? [];

            await _snapshotStore.UpsertRunInputAsync(new AutomationRunInputSnapshot
            {
                RunId = runId,
                ScenarioId = request.ScenarioId,
                ScenarioName = request.ScenarioName,
                RunConfigurationJson = request.RunConfigurationJson,
                ImportedBundleIds = bundleIds,
                CreatedAt = now,
                UpdatedAt = now
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist run input snapshot for {RunId}.", runId);
        }
    }

    public async Task<bool> CancelRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        // Path 1: zombie run (exists in the store but no in-memory state).
        // _runs is lost on every app restart, so a run that was Running when the
        // previous process died is still flagged Running in Mongo with no execution
        // task to signal.
        if (!_runs.TryGetValue(runId, out var state))
            return await CancelZombieRunAsync(runId, cancellationToken);

        bool queueCleanup;
        lock (state.Sync)
        {
            if (!state.Status.IsSuccessfulCancelTarget())
                return false;

            if (state.Status == AutomationRunStatus.Cancelled)
                return true;

            state.CancelRequested = true;
            state.Status = AutomationRunStatus.Cancelled;
            state.Error = "Cancelled by user.";
            state.FinishedAt = DateTimeOffset.UtcNow;
            state.RetentionNotice ??= RunCleanupGate.DataKeptNotice(
                state.Options.CleanupFhirData, state.Options.CleanupServiceData);
            queueCleanup = true;
        }

        // Path 2: live in-process run.
        // Flip the in-memory state, broadcast, persist. BroadcastStatus calls
        // PersistRunSummaryAsync internally, so the row is marked Cancelled in Mongo
        // before we return. The UI will see the updated status on its next refresh
        // regardless of how long abort/cleanup takes.
        _liveInjector.CloseSession(runId);
        await BroadcastStatus(state);

        try
        {
            state.RunCancellation.Cancel();
        }
        catch
        {
            // best effort
        }

        if (queueCleanup)
        {
            QueueCancellationCleanup(
                runId,
                state.FacilityId,
                state.AutomationCreatedFacility,
                state.ReportId,
                state.FhirDataLoader,
                state.ExecutionTask,
                message => WriteLog(state, message),
                state.Options.EhrSystemName);
        }

        return true;
    }

    /// <summary>
    /// Cancels a run whose in-memory state no longer exists in this process.
    /// Marks Cancelled immediately, then queues the same abort/quiesce/FHIR
    /// cleanup as a live cancel. Downstream failures must not fail the HTTP cancel.
    /// </summary>
    private async Task<bool> CancelZombieRunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var summary = await _snapshotStore.GetRunSummaryAsync(runId, cancellationToken);
        if (summary == null)
            return false;

        if (!summary.Status.IsSuccessfulCancelTarget())
            return false;

        if (summary.Status == AutomationRunStatus.Cancelled)
            return true;

        summary.Status = AutomationRunStatus.Cancelled;
        summary.Error = "Cancelled by user (no active execution in this process).";
        summary.FinishedAt = DateTimeOffset.UtcNow;
        summary.RetentionNotice ??= RunCleanupGate.DataKeptNotice(summary.RunConfigurationJson);

        await _snapshotStore.UpsertRunSummaryAsync(summary, summary.FacilityId, summary.ReportId, cancellationToken);
        await _snapshotStore.CompleteRunAsync(runId, duration: null, ct: cancellationToken);
        await _orchestrator.CompleteRunAsync(runId);
        Guid? scenarioId = null;
        try
        {
            var input = await _snapshotStore.GetRunInputAsync(runId, cancellationToken);
            scenarioId = input?.ScenarioId;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load the scenario id for TestRail publish of run {RunId}.", runId);
        }

        IReadOnlyList<TestRailRunReference> published = [];
        try
        {
            var publishRequest = new ScenarioTestRailPublishRequest
            {
                RunId = runId,
                ScenarioId = scenarioId,
                RunName = summary.RunName,
                Status = summary.Status,
                Error = summary.Error,
                FailureDetails = summary.FailureDetails ?? [],
                Logs = summary.Logs ?? [],
                StartedAt = summary.StartedAt,
                FinishedAt = summary.FinishedAt
            };
            published = await _testRailPublisher.PublishScenarioRunAsync(publishRequest, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TestRail publish failed for zombie scenario run {RunId}.", runId);
        }

        var persistedLinks = TestRailRunLinks.Copy(summary.TestRailRuns);
        if (TestRailRunLinks.AddDistinct(summary.TestRailRuns, published))
        {
            try
            {
                // The cancel request can end before this write finishes. Do not drop the link.
                await _snapshotStore.UpsertRunSummaryAsync(
                    summary, summary.FacilityId, summary.ReportId, CancellationToken.None);
            }
            catch (Exception ex)
            {
                summary.TestRailRuns = persistedLinks;
                _logger.LogError(ex, "Failed to persist the TestRail run link for zombie scenario run {RunId}.", runId);
            }
        }

        QueueCancellationCleanup(
            runId,
            summary.FacilityId,
            summary.AutomationCreatedFacility,
            summary.ReportId,
            fhirDataLoader: null,
            executionTask: null,
            writeLog: null,
            ehrSystem: summary.EhrSystem);

        await _hub.Clients.Group(runId.ToString()).SendAsync("status", summary, cancellationToken);
        await _hub.Clients.Group(RunHub.DashboardGroup).SendAsync("dashboardUpdate", summary, cancellationToken);

        _logger.LogInformation(
            "Cancelled zombie run {RunId}. Abort/quiesce queued for facility {FacilityId}.",
            runId, summary.FacilityId.SanitizeForLog());

        return true;
    }

    private void QueueCancellationCleanup(
        Guid runId,
        string? facilityId,
        bool automationCreatedFacility,
        string? reportId,
        FhirDataLoader? fhirDataLoader,
        Task? executionTask,
        Action<string>? writeLog,
        string? ehrSystem)
    {
        var initiator = _runs.TryGetValue(runId, out var run) ? run.Initiator : AutomationRunInitiator.System;
        _ = Task.Run(async () =>
        {
            using var callScope = BackgroundServiceCallScope.Begin(initiator);
            await CleanupCancelledRunInBackgroundAsync(
                runId, facilityId, automationCreatedFacility, reportId, fhirDataLoader, executionTask, writeLog, ehrSystem);
        });
    }

    private FhirDataLoader LoaderFor(string? ehrSystem)
    {
        if (string.IsNullOrWhiteSpace(ehrSystem))
        {
            return new FhirDataLoader(
                _automationConfig.FhirServerBase,
                _automationConfig.FhirServerOAuth,
                _automationConfig.FhirServerBasicAuth);
        }

        var system = _ehrCatalog.Find(ehrSystem);
        if (system is null)
        {
            _logger.LogWarning(
                "EHR system {EhrSystem} is not configured. Cancellation cleanup is using the default EHR endpoint.",
                ehrSystem.SanitizeForLog());
            return new FhirDataLoader(
                _automationConfig.FhirServerBase,
                _automationConfig.FhirServerOAuth,
                _automationConfig.FhirServerBasicAuth);
        }

        var config = EhrSystemCatalog.WithEndpoints(_automationConfig, system);
        return new FhirDataLoader(config.FhirServerBase, config.FhirServerOAuth, config.FhirServerBasicAuth);
    }

    private async Task CleanupCancelledRunInBackgroundAsync(
        Guid runId,
        string? facilityId,
        bool automationCreatedFacility,
        string? reportId,
        FhirDataLoader? fhirDataLoader,
        Task? executionTask,
        Action<string>? writeLog,
        string? ehrSystem)
    {
        try
        {
            if (executionTask != null)
            {
                // Let the running pipeline observe the cancellation token and unwind
                // cleanly before we start clawing back its outputs.
                await Task.WhenAny(executionTask, Task.Delay(TimeSpan.FromSeconds(10)));
            }

            IAutomationOutput output = writeLog != null
                ? new RunAutomationOutput(writeLog)
                : new RunAutomationOutput(message =>
                    _logger.LogInformation("Cancel cleanup {RunId}: {Message}", runId, message.SanitizeForLog()));
            output.WriteLine("Cancellation requested. Aborting pipeline work for this facility...");
            if (!string.IsNullOrWhiteSpace(facilityId)
                && !FacilityClassification.RunOwns(runId, facilityId, automationCreatedFacility, facilityId))
            {
                output.WriteLine("This facility was not created for this run. It was left alone.");
                _logger.LogInformation(
                    "Cancel cleanup left facility {FacilityId} alone. Run {RunId} does not own it.",
                    facilityId.SanitizeForLog(),
                    runId);
                facilityId = null;
            }

            using var scope = _hostServices.CreateScope();
            var dataAcqClient = scope.ServiceProvider.GetRequiredService<IDataAcquisitionServiceClient>();
            var reportClient = scope.ServiceProvider.GetRequiredService<IReportServiceClient>();
            var censusClient = scope.ServiceProvider.GetRequiredService<ICensusServiceClient>();
            var abortRegistry = scope.ServiceProvider.GetService<IPipelineAbortRegistry>();
            var settingsStore = scope.ServiceProvider.GetService<ICleanupSettingsStore>();
            var abortTtl = settingsStore != null
                ? (await settingsStore.GetEffectiveAsync(CancellationToken.None)).AbortTtl
                : scope.ServiceProvider.GetService<IOptions<LeftoverRunCleanupOptions>>()?.Value.AbortTtl
                  ?? TimeSpan.FromDays(14);
            var loader = fhirDataLoader ?? LoaderFor(ehrSystem);

            await RunCleanupHelper.CleanupCancelledRunAsync(
                dataAcqClient,
                censusClient,
                reportClient,
                abortRegistry,
                loader,
                output,
                facilityId,
                reportId,
                abortTtl,
                CancellationToken.None);

            await _orchestrator.CompleteRunAsync(runId);
            output.WriteLine("Cancellation cleanup complete.");
        }
        catch (Exception ex)
        {
            // A failure in background cleanup must never fail Cancel or crash the host.
            // The run is already marked Cancelled; leftover work can be retried from Cleanup.
            _logger.LogError(ex, "Background cancellation cleanup failed for run {RunId}.", runId);
        }
    }

    public async Task<AutomationRunIndexViewModel> GetRunsPageAsync(int pageNumber = 1, int pageSize = 20, string? sortBy = null, bool sortDescending = true, CancellationToken cancellationToken = default, DateTimeOffset? createdFromUtc = null, DateTimeOffset? createdBeforeUtc = null)
    {
        var page = await _snapshotStore.GetRunsPageAsync(
            pageNumber,
            pageSize,
            sortBy,
            sortDescending,
            cancellationToken,
            createdFromUtc,
            createdBeforeUtc);

        return new AutomationRunIndexViewModel
        {
            Runs = page.Items,
            PageNumber = page.PageNumber,
            PageSize = page.PageSize,
            TotalCount = page.TotalCount,
            // Echo the *normalized* sort back so the view can render its
            // active-column indicator and build correct sort-toggle URLs.
            // Empty/unrecognized sortBy resolves to "createdAt".
            SortBy = NormalizeSortBy(sortBy),
            SortDescending = sortDescending,
        };
    }

    private static string NormalizeSortBy(string? sortBy) =>
        (sortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "runname"      => "runName",
            "patientcount" => "patientCount",
            "seed"         => "seed",
            "status"       => "status",
            "finishedat"   => "finishedAt",
            "createdat"    => "createdAt",
            _              => "createdAt",
        };

    public async Task<AutomationRunSummary?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (_runs.TryGetValue(runId, out var state))
            return ToSummary(state);

        var summary = await _snapshotStore.GetRunSummaryAsync(runId, cancellationToken);
        if (summary == null)
            return null;

        summary.Logs = await _snapshotStore.GetLogsAsync(runId, cancellationToken);
        return summary;
    }

    public async Task<AutomationRunSummary?> GetRunForDisplayAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        if (_runs.TryGetValue(runId, out var state))
            return ToSummary(state, includeLogs: false);

        var summary = await _snapshotStore.GetRunSummaryAsync(runId, cancellationToken);
        if (summary != null)
            summary.Logs = [];
        return summary;
    }

    public async Task<bool> DeleteRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        AutomationRunSummary? summary;

        if (_runs.TryGetValue(runId, out var state))
        {
            summary = ToSummary(state);
            if (summary.Status is not AutomationRunStatus.Succeeded and not AutomationRunStatus.Failed and not AutomationRunStatus.Cancelled)
                return false;

            _runs.TryRemove(runId, out _);
        }
        else
        {
            summary = await _snapshotStore.GetRunSummaryAsync(runId, cancellationToken);
            if (summary == null)
                return false;
            if (summary.Status is not AutomationRunStatus.Succeeded and not AutomationRunStatus.Failed and not AutomationRunStatus.Cancelled)
                return false;
        }

        // Stop the poller and remove the rows while holding the run gate.
        // A write that already holds the gate finishes first. A write that
        // arrives afterwards sees no run row and does not recreate the documents.
        await _orchestrator.QuiesceForDeleteAsync(
            runId,
            token => _snapshotStore.DeleteRunAsync(runId, token),
            cancellationToken);
        return true;
    }

    public async Task<PipelineSummarySnapshotBuilder.PipelineSummarySnapshot?> GetPipelineSnapshotAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        // Always read from Mongo â€” the poller writes domain data there,
        // and logs are persisted as they're written. One data flow, no branching.
        var summary = await _snapshotStore.GetRunSummaryAsync(runId, cancellationToken);

        // For a live run that hasn't been persisted yet, fall back to in-memory for basic fields.
        string? facilityId;
        string? reportId;
        List<string> logs;
        AutomationRunStatus status;

        if (_runs.TryGetValue(runId, out var state))
        {
            lock (state.Sync)
            {
                facilityId = state.FacilityId;
                reportId = state.ReportId;
                logs = state.Logs.ToList();
            }
            status = state.Status;
        }
        else if (summary != null)
        {
            facilityId = summary.FacilityId;
            reportId = summary.ReportId;
            logs = await _snapshotStore.GetLogsAsync(runId, cancellationToken);
            status = summary.Status;
        }
        else
        {
            return null;
        }

        var isFinal = status.IsTerminal();

        try
        {
            // Build snapshot from store-cached domain data (zero API calls).
            AcquisitionLogChart? acquisitionChart = null;
            var builder = new PipelineSummarySnapshotBuilder(async (scheduleId, fId) =>
            {
                var schedule = await SafeGetDomainAsync<PipelineDataReader.ReportScheduleInfo>(runId, "schedule", cancellationToken);
                var entryRollup = await SafeGetDomainAsync<PipelineDataReader.ReportEntryRollup>(runId, "entries", cancellationToken);
                var entries = entryRollup == null
                    ? await SafeGetDomainAsync<List<PipelineDataReader.ReportEntryInfo>>(runId, "entries", cancellationToken) ?? []
                    : [];
                var populationCounts = await ReadPopulationCountsAsync(runId, cancellationToken);
                var acquisitionSummary = await SafeGetDomainAsync<PipelineDataReader.AcquisitionSummaryInfo>(runId, "acquisitionSummary", cancellationToken);
                acquisitionChart = await SafeGetDomainAsync<AcquisitionLogChart>(runId, "acquisitionLogs", cancellationToken);
                var acquisitionLogs = acquisitionChart == null
                    ? await SafeGetDomainAsync<List<PipelineDataReader.AcquisitionLogInfo>>(runId, "acquisitionLogs", cancellationToken) ?? []
                    : [];
                var measureResources = await SafeGetDomainAsync<List<PipelineDataReader.PatientResourceTypeCount>>(runId, "measureResources", cancellationToken) ?? [];
                var validatorResults = await SafeGetDomainAsync<List<PipelineSummarySnapshotBuilder.ValidatorResultSnapshot>>(runId, "validatorResults", cancellationToken);

                _logger.LogDebug(
                    "[Snapshot][{RunId}] Domain data: schedule={HasSchedule}, entries={EntryCount}, populations={PopCount}, acqSummary={HasAcqSummary} (logs={AcqLogs}), measureRes={MeasureCount}",
                    runId,
                    schedule != null,
                    entryRollup?.EntryCount ?? entries.Count,
                    populationCounts?.ReportTypeCount ?? 0,
                    acquisitionSummary != null,
                    acquisitionSummary?.TotalLogs ?? 0,
                    measureResources.Count);

                return new PipelineSummarySnapshotBuilder.ResolvedDomainData
                {
                    Schedule = schedule,
                    Entries = entries,
                    EntryRollup = entryRollup,
                    PopulationCounts = populationCounts,
                    AcquisitionSummary = acquisitionSummary,
                    AcquisitionLogs = acquisitionLogs,
                    MeasureEvalResourceCounts = measureResources,
                    ValidatorResults = validatorResults
                };
            });

            var snapshot = await builder.BuildAsync(facilityId, reportId, logs, cancellationToken);
            if (acquisitionChart != null)
                acquisitionChart.Apply(snapshot.DataAcquisition, snapshot.DataAcquisition.ResourceCount, snapshot.GeneratedAt);
            snapshot.IsFinal = isFinal;
            return snapshot;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pipeline snapshot build failed for run {RunId} (facility={FacilityId}, report={ReportId})", runId, facilityId, reportId);

            try
            {
                var line = $"[{DateTimeOffset.Now:HH:mm:ss}] [Snapshot] ERROR: {ex.GetType().Name}: {ex.Message}";
                await _snapshotStore.AppendLogsAsync(runId, [line], CancellationToken.None);
            }
            catch
            {
                // best effort only
            }

            return new PipelineSummarySnapshotBuilder.PipelineSummarySnapshot
            {
                GeneratedAt = DateTimeOffset.UtcNow,
                FacilityId = facilityId,
                ReportId = reportId,
                IsFinal = isFinal
            };
        }
    }

    public async Task<GenerationManifestSnapshot?> GetGenerationManifestAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        return await SafeGetDomainAsync<GenerationManifestSnapshot>(runId, "generationManifest", cancellationToken);
    }

    public async Task<AbsUploadSnapshot?> GetAbsUploadSnapshotAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        return await SafeGetDomainAsync<AbsUploadSnapshot>(runId, "absUpload", cancellationToken);
    }

    public Task<RunDashboardStats> GetDashboardStatsAsync(CancellationToken cancellationToken = default)
    {
        // Snapshot live in-memory runs so the aggregator can merge any that
        // haven't yet been persisted (brand-new runs round-trip through Mongo
        // on the next BroadcastStatus tick).
        var inMemory = _runs.Values.Select(state => ToSummary(state)).ToList();
        return _dashboardAggregator.BuildAsync(inMemory, cancellationToken);
    }

    public async Task<PatientStateEvent> InjectAdmitAsync(
        Guid runId,
        string? patientId,
        string source,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureLiveWindowOpen(runId);
        try
        {
            return await _liveInjector.AdmitAsync(runId, patientId, source, notes, cancellationToken);
        }
        catch (LiveInjectionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live admit failed for run {RunId}.", runId);
            throw new LiveInjectionException(ex.Message, StatusCodes.Status500InternalServerError);
        }
    }

    public async Task<PatientStateEvent> InjectDischargeAsync(
        Guid runId,
        string patientId,
        string source,
        string? notes = null,
        CancellationToken cancellationToken = default)
    {
        EnsureLiveWindowOpen(runId);
        try
        {
            return await _liveInjector.DischargeAsync(runId, patientId, source, notes, cancellationToken);
        }
        catch (LiveInjectionException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Live discharge failed for run {RunId}.", runId);
            throw new LiveInjectionException(ex.Message, StatusCodes.Status500InternalServerError);
        }
    }

    public Task<IReadOnlyList<PatientStateEvent>> GetLiveEventsAsync(Guid runId, CancellationToken cancellationToken = default)
        => _liveInjector.GetEventsAsync(runId, cancellationToken);

    public async Task<LivePatientPoolEntry> GenerateLivePoolPatientAsync(
        Guid runId,
        string source,
        CancellationToken cancellationToken = default)
    {
        _ = source;
        EnsureLiveWindowOpen(runId);
        return await InvokeLivePoolAsync(
            () => _liveInjector.GeneratePoolPatientAsync(runId, source, cancellationToken),
            ex => _logger.LogError(ex, "Live generate failed for run {RunId}.", runId));
    }

    public async Task<LivePatientPoolEntry> UploadLivePoolPatientAsync(
        Guid runId,
        string content,
        string? fileName,
        string source,
        CancellationToken cancellationToken = default)
    {
        _ = source;
        EnsureLiveWindowOpen(runId);
        return await InvokeLivePoolAsync(
            () => _liveInjector.UploadPoolPatientAsync(runId, content, fileName, source, cancellationToken),
            ex => _logger.LogError(ex, "Live upload failed for run {RunId}.", runId));
    }

    public async Task<LivePatientPoolEntry> ReferenceLivePoolPatientAsync(
        Guid runId,
        string patientId,
        string source,
        CancellationToken cancellationToken = default)
    {
        _ = source;
        EnsureLiveWindowOpen(runId);
        return await InvokeLivePoolAsync(
            () => _liveInjector.ReferencePoolPatientAsync(runId, patientId, source, cancellationToken),
            ex => _logger.LogError(ex, "Live reference failed for run {RunId}.", runId));
    }

    /// <summary>
    /// Live pool calls keep <see cref="LiveInjectionException"/> and cancellation.
    /// Any other exception becomes a 500 <see cref="LiveInjectionException"/>.
    /// </summary>
    internal static async Task<T> InvokeLivePoolAsync<T>(Func<Task<T>> action, Action<Exception> logFault)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (LiveInjectionException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var operationFailures = OperationFailedException.Collect(ex);
            if (operationFailures.Count > 0)
                throw new LiveInjectionException(operationFailures[0].OneLineSummary, StatusCodes.Status500InternalServerError);

            logFault(ex);
            throw new LiveInjectionException(ex.Message, StatusCodes.Status500InternalServerError);
        }
    }

    public Task<LivePatientStateSnapshot> GetLivePatientStateAsync(Guid runId, CancellationToken cancellationToken = default)
        => _liveInjector.GetStateAsync(runId, cancellationToken);

    private void EnsureLiveWindowOpen(Guid runId)
    {
        if (!_runs.TryGetValue(runId, out var state) || state.Status != AutomationRunStatus.LiveWindowOpen)
            throw new LiveInjectionException("Live window is not accepting injections.", StatusCodes.Status409Conflict);
    }

    private void WriteLog(MutableRunState state, string message)
    {
        var line = $"[{DateTimeOffset.Now:HH:mm:ss}] {message}";
        lock (state.Sync)
        {
            state.Logs.Add(line);
            if (state.Logs.Count > 4000)
            {
                state.Logs.RemoveRange(0, 500);
                state.LogTrimmed = true;
            }

            BeginLogAppend(state);
            // The store assigns a sequence number only after its Mongo calls. Overlapping
            // appends can take those numbers out of write order, and publish sorts by them.
            var prior = state.LogPersistChain ?? Task.CompletedTask;
            state.LogPersistChain = prior.ContinueWith(
                _ => PersistLogLineAsync(state, line),
                CancellationToken.None,
                TaskContinuationOptions.RunContinuationsAsynchronously,
                TaskScheduler.Default).Unwrap();
        }

        _ = _hub.Clients.Group(state.RunId.ToString()).SendAsync("log", line);
    }

    private static void BeginLogAppend(MutableRunState state)
    {
        if (state.PendingLogAppends == 0)
            state.LogAppendIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        state.PendingLogAppends++;
    }

    private void FinishLogAppend(MutableRunState state)
    {
        TaskCompletionSource? completed = null;
        lock (state.Sync)
        {
            state.PendingLogAppends--;
            if (state.PendingLogAppends == 0)
            {
                completed = state.LogAppendIdle;
                state.LogAppendIdle = null;
            }
        }

        completed?.TrySetResult();
    }

    private async Task PersistLogLineAsync(MutableRunState state, string line)
    {
        try
        {
            await _snapshotStore.AppendLogsAsync(state.RunId, [line]);
        }
        catch
        {
            // log persistence is best-effort
            lock (state.Sync)
                state.FailedLogAppends++;
        }
        finally
        {
            FinishLogAppend(state);
        }
    }

    private static Task WaitForLogAppendsAsync(MutableRunState state)
    {
        lock (state.Sync)
        {
            if (state.PendingLogAppends == 0)
                return Task.CompletedTask;
            return state.LogAppendIdle?.Task ?? Task.CompletedTask;
        }
    }

    private static readonly TimeSpan LogPublishWait = TimeSpan.FromSeconds(15);

    private Task<(IReadOnlyList<string> Lines, bool MayBeIncomplete)> ReadLogsForPublishAsync(MutableRunState state)
        => ReadLogsForPublishAsync(state, _snapshotStore, _logger);

    /// <summary>
    /// The Run Details page shows the persisted log once the run is no longer in memory,
    /// and the open page has every line as it was written. The in-memory list drops the
    /// oldest lines once it passes 4,000, so publish reads the store after those appends finish.
    /// A stuck store must not block the result post, so the wait is bounded. When the in-memory
    /// log is still complete, a timed-out or failed append uses that list: the store is missing
    /// those lines. Once the in-memory list has been trimmed, the store is the only copy of the
    /// earlier lines. The store read uses the same budget on its own token. A cancelled run has
    /// already cancelled <see cref="MutableRunState.RunCancellation"/>, and linking that token
    /// would skip the store and publish the trimmed list. When the list has been trimmed and an
    /// append failed, neither copy has every line, and the publish request says so.
    /// </summary>
    internal static async Task<(IReadOnlyList<string> Lines, bool MayBeIncomplete)> ReadLogsForPublishAsync(
        MutableRunState state,
        ISnapshotStore snapshotStore,
        ILogger logger)
    {
        var appendsSettled = true;
        try
        {
            await WaitForLogAppendsAsync(state).WaitAsync(LogPublishWait);
        }
        catch (Exception ex)
        {
            appendsSettled = false;
            logger.LogWarning(ex,
                "Persisted logs for run {RunId} were still writing when TestRail publish started. Using the in-memory log.",
                state.RunId);
        }

        bool trimmed;
        int failedAppends;
        lock (state.Sync)
        {
            trimmed = state.LogTrimmed;
            failedAppends = state.FailedLogAppends;
        }

        // Untrimmed memory still has every line. Prefer it when the store is short.
        // Trimmed memory plus a failed append means neither copy is complete.
        var mayBeIncomplete = trimmed && failedAppends > 0;
        var memoryIsComplete = !trimmed && (!appendsSettled || failedAppends > 0);
        if (!memoryIsComplete)
        {
            try
            {
                using var readTimeout = new CancellationTokenSource(LogPublishWait);
                var persisted = await snapshotStore.GetLogsAsync(state.RunId, readTimeout.Token);
                if (persisted.Count > 0)
                    return (persisted, mayBeIncomplete);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Could not read persisted logs for TestRail publish of run {RunId}. Using the in-memory log.",
                    state.RunId);
            }
        }

        lock (state.Sync)
            return (state.Logs.ToList(), mayBeIncomplete);
    }

    private async Task BroadcastStatus(MutableRunState state)
    {
        await _hub.Clients.Group(state.RunId.ToString()).SendAsync("status", ToSummary(state));
        await _hub.Clients.Group(RunHub.DashboardGroup).SendAsync("dashboardUpdate", ToSummary(state));
        await PersistRunSummaryAsync(state);
    }

    private async Task TryPublishToTestRailAsync(MutableRunState state)
    {
        if (!state.Status.IsTerminal())
            return;
        if (Interlocked.Exchange(ref state.TestRailPublished, 1) != 0)
            return;

        try
        {
            var (logs, logsMayBeIncomplete) = await ReadLogsForPublishAsync(state);
            List<string> failureDetails;
            lock (state.Sync)
                failureDetails = state.FailureDetails.ToList();

            var publishRequest = new ScenarioTestRailPublishRequest
            {
                RunId = state.RunId,
                ScenarioId = state.ScenarioId,
                RunName = state.RunNameOverride ?? state.Scenario.ToString(),
                Status = state.Status,
                Error = state.Error,
                FailureDetails = failureDetails,
                Logs = logs,
                LogsMayBeIncomplete = logsMayBeIncomplete,
                StartedAt = state.StartedAt,
                FinishedAt = state.FinishedAt
            };
            var published = await _testRailPublisher.PublishScenarioRunAsync(publishRequest);
            await RecordTestRailRunsAsync(state.RunId, published);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TestRail publish failed for scenario run {RunId}.", state.RunId);
        }
    }

    /// <summary>
    /// Stores TestRail runs that accepted this automation run's results.
    /// The same run id is kept once. A missing automation run is left unchanged.
    /// </summary>
    internal Task RecordTestRailRunsAsync(
        Guid runId,
        IReadOnlyList<TestRailRunReference> runs,
        CancellationToken cancellationToken = default)
    {
        _runs.TryGetValue(runId, out var state);
        return _testRailRunLinks.RecordAsync(
            runId,
            runs,
            state,
            TryPersistRunSummaryAsync,
            state => ToSummary(state),
            cancellationToken);
    }

    private async Task PersistOwnershipAsync(MutableRunState state)
    {
        // Independent of run cancellation. CancelRunAsync persists a summary before it
        // cancels the run token, and that write must not abort this marker.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        const int attempts = 3;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            try
            {
                var summary = ToSummary(state);
                if (!summary.AutomationCreatedFacility)
                    return;

                await _snapshotStore.MarkAutomationCreatedFacilityAsync(
                    summary, summary.FacilityId ?? string.Empty, budget.Token);
                return;
            }
            catch (OperationCanceledException) when (budget.IsCancellationRequested)
            {
                throw new InvalidOperationException(
                    $"Ownership summary persist timed out for {state.RunId}.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException && attempt < attempts)
            {
                _logger.LogWarning(ex,
                    "Ownership summary persist failed for {RunId}; retrying.", state.RunId);
                await Task.Delay(TimeSpan.FromMilliseconds(200 * attempt), budget.Token);
            }
        }
    }

    private Task PersistRunSummaryAsync(MutableRunState state) =>
        TryPersistRunSummaryAsync(state);

    private async Task<bool> TryPersistRunSummaryAsync(MutableRunState state)
    {
        try
        {
            await WriteRunSummaryAsync(state, CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            // Logged at Error: when this throws, the run exists only in-memory and
            // never appears in the Recent Runs table (which is a pure Mongo read
            // with no in-memory merge). Silent Warning-level logging previously
            // masked exactly that failure mode.
            _logger.LogError(ex,
                "Failed to persist run summary for {RunId}. The run will be visible " +
                "on the dashboard KPIs (via the in-memory merge) but will NOT appear " +
                "in the Recent Runs table until a successful upsert lands.",
                state.RunId);
            return false;
        }
    }

    private async Task WriteRunSummaryAsync(MutableRunState state, CancellationToken cancellationToken)
    {
        AutomationRunSummary summary;
        string? facilityId;
        string? reportId;

        lock (state.Sync)
        {
            summary = ToSummary(state);
            facilityId = state.FacilityId;
            reportId = state.ReportId;
        }

        summary.RunConfigurationJson = null;
        await _snapshotStore.UpsertRunSummaryAsync(summary, facilityId, reportId, cancellationToken);
    }

    private async Task<PipelineDataReader.PopulationCountSnapshot?> ReadPopulationCountsAsync(
        Guid runId,
        CancellationToken cancellationToken)
    {
        var counts = await SafeGetDomainAsync<PipelineDataReader.PopulationCountSnapshot>(runId, "populations", cancellationToken);
        if (counts != null)
            return counts;

        var legacy = await SafeGetDomainAsync<List<PipelineDataReader.ReportPopulationInfo>>(runId, "populations", cancellationToken);
        return legacy == null ? null : RunHistorySlim.ToPopulationCounts(legacy);
    }

    /// <summary>
    /// Reads a single domain snapshot from the store, returning null on any failure
    /// so one broken domain doesn't take down the entire snapshot.
    /// </summary>
    private async Task<T?> SafeGetDomainAsync<T>(Guid runId, string domain, CancellationToken ct) where T : class
    {
        try
        {
            return (await _snapshotStore.GetDomainAsync<T>(runId, domain, ct))?.Data;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Snapshot][{RunId}] Failed to read domain '{Domain}' (type={Type})", runId, domain, typeof(T).Name);

            try
            {
                var line = $"[{DateTimeOffset.Now:HH:mm:ss}] [Snapshot][{domain}] ERROR: {ex.GetType().Name}: {ex.Message}";
                await _snapshotStore.AppendLogsAsync(runId, [line], CancellationToken.None);
            }
            catch
            {
                // best effort only
            }

            return null;
        }
    }

    private static AutomationRunSummary ToSummary(MutableRunState state, bool includeLogs = true)
    {
        lock (state.Sync)
        {
            return new AutomationRunSummary
            {
                RunId = state.RunId,
                RunName = state.RunNameOverride ?? GetRunName(state.Scenario, state.Options.SelectedMeasures),
                Scenario = state.Scenario,
                SelectedMeasure = string.Join(", ", state.Options.SelectedMeasures.Select(ProfiledMeasureCatalog.GetDisplayName)),
                PatientCount = (state.Options.PatientProfiles is { Count: > 0 }
                    ? state.Options.PatientProfiles.Count
                    : state.Options.PatientCount)
                    + state.Options.ImportedPatientIds.Count
                    + state.Options.ImportedPatientBundles.Count,
                ResourcesPerPatient = state.Options.ResourcesPerPatient,
                Seed = state.Options.Seed,
                IsMetricsRun = state.Options.IsMetricsRun,
                RunConfigurationJson = state.RunConfigurationJson,
                Status = state.Status,
                CreatedAt = state.CreatedAt,
                StartedAt = state.StartedAt,
                FinishedAt = state.FinishedAt,
                Error = state.Error,
                RetentionNotice = state.RetentionNotice,
                InitiatedById = state.Initiator.Id,
                InitiatedByName = state.Initiator.Name,
                FailureDetails = state.FailureDetails.ToList(),
                FacilityId = state.FacilityId,
                AutomationCreatedFacility = state.AutomationCreatedFacility,
                ReportId = state.ReportId,
                GeneratedTemplateCacheVersionId = state.GeneratedTemplateCacheVersionId,
                GeneratedTemplateCacheVersionNumber = state.GeneratedTemplateCacheVersionNumber,
                GeneratedTemplateCacheScenarioKey = state.GeneratedTemplateCacheScenarioKey,
                GeneratedTemplateSetHash = state.GeneratedTemplateSetHash,
                TestRailRuns = TestRailRunLinks.Copy(state.TestRailRuns),
                EhrSystem = state.Options.EhrSystemName,
                Logs = includeLogs ? state.Logs.ToList() : []
            };
        }
    }

    private static string GetRunName(AutomationScenarioKind scenario, List<ProfiledMeasureType> selectedMeasures)
    {
        if (scenario != AutomationScenarioKind.Custom)
            return scenario.ToString();

        if (selectedMeasures.Count > 1)
            return "Custom-MultiMeasure";

        return selectedMeasures.FirstOrDefault() switch
        {
            ProfiledMeasureType.NhsnGlycemicControlHypoglycemicInitialPopulation => "Custom-HYPO",
            ProfiledMeasureType.NhsnAcuteCareHospitalDailyInitialPopulation => "Custom-Daily-ACH",
            ProfiledMeasureType.NhsnAcuteCareHospitalMonthlyInitialPopulation => "Custom-Monthly-ACH",
            _ => "Custom"
        };
    }
}

using Automation.UI.Models;
using Automation.UI.Services.Persistence;
using LantanaGroup.Automation;
using LantanaGroup.Automation.Diagnostics;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Automation.Helpers;
using LantanaGroup.Link.Automation.Link;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Automation.Link.Services;
using LantanaGroup.Link.Automation.Link.Validation;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Sdk.DependencyInjection;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Integration.MockDmrp;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.UI.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Task = System.Threading.Tasks.Task;

namespace Automation.UI.Services;

/// <summary>
/// Executes the long-running automation pipeline for a single in-flight run:
/// per-run DI scope, FHIR generation/upload, facility setup, report generation
/// (and optional regeneration), validators, and cleanup.
/// <para>
/// Extracted from <see cref="AutomationRunManager"/> so the lifecycle/state
/// concerns stay in the manager and the pipeline orchestration lives here in
/// one focused class. The executor never touches the in-process run dictionary
/// or SignalR directly &mdash; it talks to the manager through the
/// <see cref="ExecutorCallbacks"/> hooks below, which lets the manager keep
/// authoritative ownership of state mutation, broadcast, and persistence.
/// </para>
/// </summary>
internal sealed class RunExecutor
{
    private async Task SaveReportManifestAsync(
        MutableRunState state,
        string? facilityId,
        string? reportId,
        IAutomationOutput output,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(facilityId) || string.IsNullOrWhiteSpace(reportId))
            return;
        try
        {
            using var scope = _hostServices.CreateScope();
            var saver = scope.ServiceProvider.GetService<IReportManifestSaver>();
            if (saver is null)
                return;
            var saved = await saver.SaveAsync(facilityId, reportId, state.RunId, cancellationToken);
            output.WriteLine(saved ? "Report manifest saved." : "Report manifest was not saved.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            output.WriteLine("WARNING: Report manifest save failed: " + ex.Message);
        }
    }

    private const ScheduledInpatientPattern DefaultScheduledInpatientPattern = ScheduledInpatientPattern.AdmittedBeforePeriodRemainsInpatientAfterPeriod;

    private readonly AutomationConfig _automationConfig;
    private readonly IServiceProvider _hostServices;
    private readonly ISnapshotStore _snapshotStore;
    private readonly RunSnapshotOrchestrator _orchestrator;
    private readonly QueryPlanTemplateResolver _queryPlanResolver;
    private readonly NormalizationSuiteResolver _normalizationSuiteResolver;
    private readonly OrganizationResourceMapTemplateResolver _organizationResourceMapResolver;
    private readonly ImportedBundleExecutionResolver _importedBundleResolver;
    private readonly IGeneratedPatientTemplateCache _generatedTemplateCache;
    private readonly GeneratedTemplateCacheVersionStore _generatedTemplateVersionStore;
    private readonly bool _suppressExternalManifest;
    private readonly bool _includePatientAggregatorOrganizationResource;
    private readonly string _includePatientAggregatorOrganizationResourceSource;
    private readonly ReportAbsManifestValidator.OperationOutcomeExpectationSettings _operationOutcomeExpectations;
    private readonly string _operationOutcomeExpectationSource;
    private readonly ILogger _logger;
    private readonly ILivePatientEventInjector _liveInjector;
    private readonly SharedEhrWorkRegistry _sharedEhrWork = new();
    private readonly IReadOnlyList<(string Name, string Url)> _monitoredServiceHealthUrls;
    private readonly TimeSpan _serviceHealthInterval;
    private readonly TimeSpan _serviceOutageThreshold;

    internal sealed record GenerationPipelineRequest(
        IReadOnlyList<ProfiledMeasureType> SelectedMeasures,
        IReadOnlyList<PatientProfile> Profiles,
        IReadOnlyList<ImportedPatientInput>? ImportedPatients,
        IGeneratedPatientTemplateCache? GeneratedTemplateCache);

    public RunExecutor(
        AutomationConfig automationConfig,
        IServiceProvider hostServices,
        ISnapshotStore snapshotStore,
        RunSnapshotOrchestrator orchestrator,
        QueryPlanTemplateResolver queryPlanResolver,
        NormalizationSuiteResolver normalizationSuiteResolver,
        OrganizationResourceMapTemplateResolver organizationResourceMapResolver,
        ImportedBundleExecutionResolver importedBundleResolver,
        IGeneratedPatientTemplateCache generatedTemplateCache,
        GeneratedTemplateCacheVersionStore generatedTemplateVersionStore,
        IConfiguration configuration,
        ILogger logger,
        ILivePatientEventInjector liveInjector)
    {
        _automationConfig = automationConfig;
        _monitoredServiceHealthUrls = BuildMonitoredServiceHealthUrls(configuration);
        _serviceHealthInterval = TimeSpan.FromSeconds(configuration.GetValue<int?>("ServiceHealth:CheckIntervalSeconds") ?? 5);
        _serviceOutageThreshold = TimeSpan.FromSeconds(configuration.GetValue<int?>("ServiceHealth:OutageThresholdSeconds") ?? 120);

        if (_serviceHealthInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(configuration),
                "ServiceHealth:CheckIntervalSeconds must be greater than zero.");

        if (_serviceOutageThreshold <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(
                nameof(configuration),
                "ServiceHealth:OutageThresholdSeconds must be greater than zero.");

        _hostServices = hostServices;
        _snapshotStore = snapshotStore;
        _orchestrator = orchestrator;
        _queryPlanResolver = queryPlanResolver;
        _normalizationSuiteResolver = normalizationSuiteResolver;
        _organizationResourceMapResolver = organizationResourceMapResolver;
        _importedBundleResolver = importedBundleResolver;
        _generatedTemplateCache = generatedTemplateCache;
        _generatedTemplateVersionStore = generatedTemplateVersionStore;
        _suppressExternalManifest = configuration.GetValue<bool>("ExternalBlobStorage:SuppressManifest");
        var includeOrg = ResolveIncludePatientAggregatorOrganizationResource(configuration);
        _includePatientAggregatorOrganizationResource = includeOrg.Value;
        _includePatientAggregatorOrganizationResourceSource = includeOrg.Source;
        var ooExpectations = ResolveOperationOutcomeExpectations(configuration);
        _operationOutcomeExpectations = ooExpectations.Settings;
        _operationOutcomeExpectationSource = ooExpectations.Source;
        _logger = logger;
        _liveInjector = liveInjector;
    }

    internal static IReadOnlyList<(string Name, string Url)>
    BuildMonitoredServiceHealthUrls(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var monitoredServices = new List<(string Name, string Url)>();

        void AddMonitoredService(string name, string configurationKey)
        {
            var serviceUrl = configuration[configurationKey];

            if (string.IsNullOrWhiteSpace(serviceUrl))
                return;

            serviceUrl = serviceUrl.Trim().TrimEnd('/');

            if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp &&
                 uri.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException(
                    $"{configurationKey} must be an absolute HTTP or HTTPS URL.",
                    nameof(configuration));
            }

            monitoredServices.Add((name, $"{serviceUrl}/health"));
        }

        AddMonitoredService(
            "Terminology",
            "ServiceRegistry:TerminologyServiceUrl");

        AddMonitoredService(
            "Validation",
            "ServiceRegistry:ValidationServiceUrl");

        return monitoredServices;
    }

    private static (bool Value, string Source) ResolveIncludePatientAggregatorOrganizationResource(IConfiguration configuration)
    {
        var shared = TryGetBool(configuration, "PatientAggregator:IncludeOrganizationResource");
        if (shared.HasValue)
            return (shared.Value, "PatientAggregator:IncludeOrganizationResource");

        return (false, "default(false)");
    }

    private static bool? TryGetBool(IConfiguration configuration, string key)
    {
        var raw = configuration[key];
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        return bool.TryParse(raw, out var parsed) ? parsed : null;
    }

    private static (ReportAbsManifestValidator.OperationOutcomeExpectationSettings Settings, string Source)
        ResolveOperationOutcomeExpectations(IConfiguration configuration)
    {
        var validationCandidates = new[]
        {
            "/pre-qualification/write-pre-qual-operation-outcome",
            "pre-qualification.write-pre-qual-operation-outcome"
        };

        foreach (var key in validationCandidates)
        {
            var value = TryGetBool(configuration, key);
            if (!value.HasValue)
                continue;

            return (
                new ReportAbsManifestValidator.OperationOutcomeExpectationSettings(value.Value),
                key);
        }

        return (ReportAbsManifestValidator.OperationOutcomeExpectationSettings.Default, "default(false)");
    }

    /// <summary>
    /// Hooks the executor uses to talk back to the owning <see cref="AutomationRunManager"/>.
    /// Keeping these as delegates (rather than a manager reference) avoids a circular
    /// dependency and makes the executor's collaboration surface explicit.
    /// </summary>
    public sealed record ExecutorCallbacks(
        IAutomationOutput Output,
        Func<Task> BroadcastStatus,
        Func<Task> PersistRunSummary,
        Func<Task> PersistOwnership);

    public async Task ExecuteAsync(
        MutableRunState state,
        ExecutorCallbacks callbacks,
        CancellationToken cancellationToken)
    {
        var output = callbacks.Output;

        ServiceProvider? runServices = null;
        IMockDmrpServiceClient? mockDmrpClientForCleanup = null;
        var cleanupMockDmrpEntries = false;
        var cleanupAttempted = false;
        var removedFhir = false;
        var removedService = false;
        var serviceKeptUnowned = false;
        var provisioningScope = new LiveProvisioningScope();
        LiveProvisioningDrainResult? successDrain = null;
        var runScopeReleased = 0;

        void NoteLiveProvisioningDeferred(string notice)
        {
            _logger.LogWarning(
                "{Notice} Run {RunId}.",
                notice,
                state.RunId);
            output.WriteLine(notice);
        }

        // The run token is often already cancelled by the time the scope is released.
        // Deferred expunge still has to finish; the caller's token must not abandon it.
        async Task ExpungeDeferredPathsAsync(IReadOnlyList<string> paths, CancellationToken expungeToken)
        {
            if (paths.Count == 0)
                return;

            var loader = state.FhirDataLoader;
            if (loader is null)
            {
                output.WriteLine(
                    $"WARNING: {paths.Count} FHIR resource(s) still need expunge, and this run has no FHIR loader.");
                return;
            }

            try
            {
                var purge = await loader.DeleteResourcesWithExpungeAsync(paths, expungeToken);
                if (purge.Failed > 0)
                {
                    output.WriteLine(
                        $"WARNING: {purge.Failed} deferred FHIR expunge(s) failed. {string.Join("; ", purge.Failures)}");
                }
                else
                {
                    output.WriteLine($"Expunged {purge.Succeeded} FHIR resource(s) another run had left behind.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Deferred FHIR expunge failed for run {RunId}.", state.RunId);
                output.WriteLine("WARNING: Deferred FHIR expunge failed: " + ex.Message);
            }
        }

        // Release, mock-organization cleanup, session close, and disposal of the
        // run provider. Inline on a finished drain. After a timeout, the last
        // provisioning call runs this once it has left the run-scoped services.
        async Task ReleaseOwnedRunScopeAsync()
        {
            if (Interlocked.Exchange(ref runScopeReleased, 1) != 0)
                return;

            var deferred = _sharedEhrWork.Release(state.RunId);
            await ExpungeDeferredPathsAsync(deferred, CancellationToken.None);

            var organizationId = AllocatedOrganizationId(state);
            if (cleanupMockDmrpEntries &&
                mockDmrpClientForCleanup != null &&
                !string.IsNullOrWhiteSpace(organizationId))
            {
                try
                {
                    await DeleteMockDmrpEntriesAsync(
                        mockDmrpClientForCleanup,
                        organizationId,
                        CancellationToken.None);

                    output.WriteLine(
                        $"MockDmrpApi enrollment cleanup complete for NHSN Organization ID " +
                        $"'{organizationId}'.");
                }
                catch (Exception ex)
                {
                    // Cleanup failure should not replace the actual run failure/result.
                    _logger.LogWarning(
                        ex,
                        "Failed to clean up MockDmrpApi entries for NHSN Organization ID {NhsnOrganizationId}",
                        organizationId.SanitizeForLog());

                    output.WriteLine(
                        $"WARNING: MockDmrpApi cleanup failed for " +
                        $"'{organizationId}': {ex.Message}");
                }
            }

            if (state.Options.IsLiveSimulation)
                _liveInjector.CloseSession(state.RunId);

            runServices?.Dispose();
        }

        state.Status = AutomationRunStatus.Running;
        state.StartedAt = DateTimeOffset.UtcNow;
        await callbacks.BroadcastStatus();

        GenerationManifest? generationManifest = null;
        long generationDurationMs = 0;
        IReadOnlyList<PipelineSummarySnapshotBuilder.ValidatorResultSnapshot> validatorResults = [];

        try
        {
            _sharedEhrWork.Begin(
                state.RunId,
                EhrEndpointIdentity.From(ConfigFor(state.Options.EhrSystemName)),
                AllocatedOrganizationId(state));

            var scenarioConfig = ScenarioConfigBuilder.Build(state.Scenario, state.Options);

            // Fail early when a required dependency is already unavailable.
            // Avoid generating and uploading patient data for a run that cannot complete.
            await ValidateRequiredServicesAsync(output, cancellationToken);

            var isLiveSimulation = state.Options.IsLiveSimulation;
            var usesScheduledWorkflow = ReportExecution.UsesCensusScheduleKickoff(state.Options.ReportMethod);

            // Short Kafka window so EOP jobs fire during the test. Applies to Scheduled
            // (including live) and to regenerate's prerequisite Scheduled report. The
            // regenerated report itself is Adhoc in Report. This clock is for generation;
            // live inject uses a later countdown, and StartScheduledReport reconciles dates.
            if (usesScheduledWorkflow)
            {
                var now = DateTimeOffset.UtcNow;
                var alignedNow = new DateTimeOffset(
                    now.Year, now.Month, now.Day,
                    now.Hour, now.Minute, 0,
                    TimeSpan.Zero);
                var closeMinutes = isLiveSimulation
                    ? StartScenarioRequestResolver.NormalizeReportingWindowMinutes(state.Options.ReportingWindowMinutes)
                    : ReportExecution.NonLiveScheduledCloseMinutes;
                var end = alignedNow.AddMinutes(closeMinutes);
                var start = state.Options.ReportPeriodStart ?? alignedNow.AddDays(-5);
                if (start > end)
                    start = alignedNow.AddDays(-5);

                scenarioConfig.StartDate = ToZulu(start);
                scenarioConfig.EndDate = ToZulu(end);
                if (isLiveSimulation)
                    scenarioConfig.MaxPollingDurationMinutes = Math.Max(scenarioConfig.MaxPollingDurationMinutes, closeMinutes + 30);
            }

            var services = runServices = BuildRunServiceProvider(output, ConfigFor(state.Options.EhrSystemName));

            var lokiScraper = services.GetRequiredService<LokiScraper>();
            var fhirDataLoader = services.GetRequiredService<FhirDataLoader>();
            state.FhirDataLoader = fhirDataLoader;
            if (!string.IsNullOrWhiteSpace(state.Options.EhrSystemName))
                output.WriteLine($"EHR system: {state.Options.EhrSystemName}");
            fhirDataLoader.UseOperationContext(new FhirOperationContext
            {
                RunId = state.RunId.ToString("D"),
                FacilityId = () =>
                {
                    lock (state.Sync)
                        return state.FacilityId;
                },
                Logger = _logger,
                Record = failure =>
                {
                    lock (state.Sync)
                    {
                        if (state.FailureDetails.Count < OperationFailureText.MaxRecordedFailures)
                            state.FailureDetails.Add(failure.FormattedBlock);
                    }
                }
            });
            var measureEvalClient = services.GetRequiredService<IMeasureEvalServiceClient>();
            var sdkValidationClient = services.GetRequiredService<IValidationServiceClient>();
            var dmrpClient = services.GetRequiredService<IDmrpServiceClient>();
            // Resolved only for a DMRP run, so a stack with no mock URL configured can still run the rest.
            var mockDmrpClient = state.Options.EnableDmrp
                ? services.GetRequiredService<IMockDmrpServiceClient>()
                : null;
            mockDmrpClientForCleanup = mockDmrpClient;
            var reportHelper = services.GetRequiredService<ReportApiHelper>();
            var validationHelper = services.GetRequiredService<ValidationApiHelper>();
            var reportValidator = services.GetRequiredService<ReportDatabaseValidator>();
            var reportAbsValidator = services.GetRequiredService<ReportAbsManifestValidator>();
            var dataAcqValidator = services.GetRequiredService<DataAcquisitionDatabaseValidator>();
            var normalizationValidator = services.GetRequiredService<NormalizationDatabaseValidator>();
            var hslocMappingRunValidator = services.GetRequiredService<HslocMappingRunValidator>();
            var normalizationSuiteApplicationValidator = new NormalizationSuiteApplicationValidator(output);
            var tenantValidator = services.GetRequiredService<TenantDatabaseValidator>();
            var validationResultsValidator = services.GetRequiredService<ValidationResultsValidator>();
            var vaasValidator = state.Options.EnableVaas
                ? services.GetRequiredService<VaasValidator>()
                : null;
            VaasValidator.RubricConfiguration? vaasConfiguration = null;
            var pipelineSnapshot = services.GetRequiredService<PipelineSnapshot>();
            var pipelineDataReader = services.GetRequiredService<PipelineDataReader>();

            output.WriteLine($"Starting {state.Scenario} run: {state.RunId}");
            output.WriteLine($"Measure context: {string.Join(", ", state.Options.SelectedMeasures.Select(m => $"{ProfiledMeasureCatalog.GetDisplayName(m)} ({m})"))}");
            output.WriteLine($"NHSN Organization ID: {RequireOrganizationId(state)}");
            output.WriteLine($"Generation config: patients={state.Options.PatientCount}, resourcesPerPatient={state.Options.ResourcesPerPatient}, seed={state.Options.Seed}");
            var generationConfig = ResolveFhirGenerationConfig(_automationConfig);
            output.WriteLine("FHIR generator: Thetis Engine");

            if (vaasValidator != null)
            {
                vaasConfiguration = await vaasValidator.ValidateConfigurationAsync(
                    cancellationToken);
            }

            await ValidateDmrpConfigurationAsync(
                state.Options.EnableDmrp,
                dmrpClient,
                output);

            if (state.Options.EnableDmrp)
            {
                ValidateDmrpScenario(state.Options);

                var organizationId = RequireOrganizationId(state);
                var reachable = await mockDmrpClient!.SearchEntriesAsync(
                    facilityId: organizationId,
                    pageSize: 1,
                    cancellationToken: cancellationToken);

                if (!reachable.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(
                        $"MockDmrpApi reachability check failed with HTTP {reachable.StatusCode}. " +
                        $"Response: {reachable.RawBody}");
                }

                output.WriteLine(
                    $"MockDmrpApi reachable for NHSN Organization ID " +
                    $"'{organizationId}'.");
            }

            List<string> patientIds;
            List<string> expectedSubmittedPatientIds;

            // Use the first measure for generation context (profile-driven generation picks
            // the most restrictive measure — patients qualifying for all measures must meet
            // the criteria of each). For multi-measure, the pipeline handles the union.
            var honorFacilityPieces = state.Options.HonorExplicitFacilityPieces;
            var normalizationResolution = await _normalizationSuiteResolver.ResolveAsync(
                state.Options.NormalizationSuiteId, cancellationToken, honorFacilityPieces);
            var organizationResourceMapTemplate = await _organizationResourceMapResolver.ResolveAsync(
                state.Options.OrganizationResourceMapTemplateId, cancellationToken, honorFacilityPieces);
            var generationRequirementsPlan = BuildGenerationRequirementsPlan(normalizationResolution, organizationResourceMapTemplate);

            await fhirDataLoader.WaitForServerAsync(output);

            // Resolve the query plan template early so the acquisition simulator uses the
            // same plan the scenario is configured with (not always the built-in default).
            var queryPlanResolution = await _queryPlanResolver.ResolveAsync(
                state.Options.QueryPlanTemplateId, cancellationToken, honorFacilityPieces);
            var queryPlanInput = queryPlanResolution.Input;
            var effectiveQueryPlan = queryPlanInput;
            if (effectiveQueryPlan == null)
            {
                if (honorFacilityPieces)
                {
                    throw new InvalidOperationException(
                        "No query plan is configured for this run. Choose one on the facility template or in A La Carte mode.");
                }

                effectiveQueryPlan = QueryPlanDefaults.GetDefaultAsInput();
            }
            if (!string.IsNullOrWhiteSpace(queryPlanResolution.Name))
                output.WriteLine($"Using query plan: {queryPlanResolution.Name}");

            var acquisitionSimulation = CreateAcquisitionSimulationConfig(
                effectiveQueryPlan,
                scenarioConfig.StartDate,
                scenarioConfig.EndDate,
                organizationResourceMapTemplate);

            var locationQueryCount = effectiveQueryPlan.InitialQueries.Concat(effectiveQueryPlan.SupplementalQueries)
                .Count(q => string.Equals(q.ResourceType, "Location", StringComparison.OrdinalIgnoreCase));
            var expectLocationResources = locationQueryCount > 0;
            var encounterQueryCount = effectiveQueryPlan.InitialQueries.Concat(effectiveQueryPlan.SupplementalQueries)
                .Count(q => string.Equals(q.ResourceType, "Encounter", StringComparison.OrdinalIgnoreCase));
            var expectEncounterResources = encounterQueryCount > 0;
            output.WriteLine($"Query plan Location queries: {locationQueryCount}");
            output.WriteLine($"Query plan Encounter queries: {encounterQueryCount}");
            if (locationQueryCount == 0)
                output.WriteLine("WARNING: Query plan has no Location query entries; org-location mapping cannot be exercised for this run.");
            if (encounterQueryCount == 0)
                output.WriteLine("WARNING: Query plan has no Encounter query entries; encounter mapping checks will be limited for this run.");

            var selectedMeasures = (IReadOnlyList<ProfiledMeasureType>)state.Options.SelectedMeasures;
            var profiles = state.Options.PatientProfiles;
            var importedPatients = new List<ImportedPatientInput>(
                state.Options.ImportedPatientIds.Count + state.Options.ImportedPatientBundles.Count);
            importedPatients.AddRange(state.Options.ImportedPatientIds);
            importedPatients.AddRange(await _importedBundleResolver.ResolveAsync(
                state.Options.ImportedPatientBundles,
                state.RunCancellation.Token));
            if (importedPatients.Count > 0)
            {
                var runTag = ImportedResourceRunScope.RunTag(state.RunId);
                var scopedBundle = false;
                foreach (var imported in importedPatients)
                {
                    if (imported.Source == ImportedPatientSource.Bundle && !string.IsNullOrWhiteSpace(imported.BundleJson))
                        scopedBundle = true;
                    _sharedEhrWork.Claim(
                        state.RunId,
                        ImportedResourceRunScope.Isolate(imported, runTag, fhirDataLoader.FhirServerBase.AbsoluteUri));
                }

                if (scopedBundle)
                {
                    output.WriteLine(
                        $"Imported FHIR ids for this run use tag '{runTag}' so they stay separate from another run on the same EHR.");
                }
            }

            if (profiles.Count == 0 && importedPatients.Count == 0)
            {
                // Safety net for hand-built ResolvedRunOptions (built-in scenario kinds
                // now expand in StartScenarioRequestResolver). Same All-Qualifying shape
                // the old non-profile executor branch synthesized.
                var fallback = BuildNonProfileGenerationRequest(
                    selectedMeasures,
                    state.Options.PatientCount,
                    state.Options.ResourcesPerPatient,
                    state.Options.Seed,
                    _generatedTemplateCache);
                profiles = fallback.Profiles.ToList();
            }

            var qualAllCount = profiles.Count(p => p.QualifiesForAll(selectedMeasures));
            var nqAllCount = profiles.Count(p => p.QualifiesForNone(selectedMeasures));
            var mixedCount = profiles.Count - qualAllCount - nqAllCount;
            output.WriteLine($"Using measure-eligibility profiles: {qualAllCount} qualifying-all, {nqAllCount} non-qualifying-all, {mixedCount} mixed" +
                             (importedPatients.Count > 0 ? $" + {importedPatients.Count} imported patient(s)" : string.Empty));

            // Prefetch imported FHIR once. The pipeline reuses PreLoadedEntries and does
            // not fetch $everything again. Dates outside the period are a warning only:
            // out-of-period imports are a legitimate NQ test case and we do not widen
            // the report window here.
            if (importedPatients.Count > 0)
            {
                output.WriteLine($"Pre-loading {importedPatients.Count} imported patient(s) (report period [{scenarioConfig.StartDate} ? {scenarioConfig.EndDate}])...");
                using (importedPatients.Any(p => p.Source == ImportedPatientSource.ExistingId)
                    ? _sharedEhrWork.ReserveImportLoad(state.RunId)
                    : null)
                {
                    await ImportedPatientLoader.LoadAllAsync(fhirDataLoader, importedPatients, output, state.RunCancellation.Token);
                    _sharedEhrWork.Claim(
                        state.RunId,
                        importedPatients.SelectMany(ImportedResourceRunScope.ResourcePaths));
                }

                var (impStart, impEnd) = ImportedPatientLoader.ComputeEncounterDateRange(importedPatients);
                if (impStart.HasValue || impEnd.HasValue)
                {
                    var periodStart = TryParseUtc(scenarioConfig.StartDate);
                    var periodEnd = TryParseUtc(scenarioConfig.EndDate);

                    var beforeStart = periodStart.HasValue && impStart.HasValue && impStart.Value < periodStart.Value;
                    var afterEnd = periodEnd.HasValue && impEnd.HasValue && impEnd.Value > periodEnd.Value;

                    if (beforeStart || afterEnd)
                    {
                        output.WriteLine($"  WARNING: Imported encounter dates [{impStart:yyyy-MM-dd} ? {impEnd:yyyy-MM-dd}] fall " +
                                         $"{(beforeStart ? "before" : "")}{(beforeStart && afterEnd ? "/" : "")}{(afterEnd ? "after" : "")} " +
                                         "the configured Report Period. Affected resources will be filtered by measure-eval / CQL " +
                                         "and may cause the patient to be classified non-qualifying.");
                    }
                    else
                    {
                        output.WriteLine($"  Imported encounter dates [{impStart:yyyy-MM-dd} ? {impEnd:yyyy-MM-dd}] sit inside the report period.");
                    }
                }
            }

            var generationRequest = BuildProfileGenerationRequest(
                selectedMeasures,
                profiles,
                importedPatients,
                _generatedTemplateCache);

            var generationStarted = DateTimeOffset.UtcNow;
            var pipelineResult = await FhirGenerationPipeline.GenerateAndUploadAsync(
                output,
                fhirDataLoader,
                generationRequest.SelectedMeasures,
                generationRequest.Profiles,
                state.Options.ResourcesPerPatient,
                state.Options.Seed,
                generationConfig,
                generationRequirementsPlan,
                acquisitionSimulation: acquisitionSimulation,
                importedPatients: generationRequest.ImportedPatients,
                generatedTemplateCache: generationRequest.GeneratedTemplateCache,
                maxConcurrentPatients: _automationConfig.FhirGeneration.MaxConcurrentPatients,
                measureBundleJsons: scenarioConfig.MeasureBundleJsons,
                cancellationToken: state.RunCancellation.Token);

            patientIds = pipelineResult.PatientIds;
            generationManifest = pipelineResult.Manifest;

            generationManifest.AppliedQueryPlanTemplateId = queryPlanResolution.TemplateId;
            generationManifest.AppliedQueryPlanName = queryPlanResolution.Name;

            StampManifestNormalization(generationManifest, normalizationResolution, organizationResourceMapTemplate);
            WritePatientSourceLog(output, generationManifest);
            generationDurationMs = (long)Math.Max(0, (DateTimeOffset.UtcNow - generationStarted).TotalMilliseconds);
            await BindGeneratedTemplateCacheAsync(state, pipelineResult.GeneratedTemplateKeys, output);

            expectedSubmittedPatientIds = generationManifest.PatientIds
                .Where((_, idx) => idx < generationManifest.Profiles.Count
                                   && generationManifest.Profiles[idx].IsExpectedToBeSubmitted(selectedMeasures))
                .ToList();

            if (scenarioConfig.PatientIds.Count == 0)
                scenarioConfig.PatientIds = patientIds;

            if (generationManifest != null)
            {
                await FhirAcquisitionReadiness.WaitAsync(
                    fhirDataLoader,
                    output,
                    generationManifest,
                    cancellationToken: state.RunCancellation.Token);
            }

            IReadOnlyList<PatientProfile>? profilesAlignedToPatientIds = null;
            if (generationManifest != null)
            {
                profilesAlignedToPatientIds = AlignProfilesToPatientIds(
                    patientIds,
                    generationManifest.PatientIds,
                    generationManifest.Profiles);

                if (state.Options.ReportMethod == ReportMethod.ScheduledReport && !isLiveSimulation)
                {
                    expectedSubmittedPatientIds = ComputeExpectedScheduledSubmittedPatientIds(
                        patientIds,
                        profilesAlignedToPatientIds,
                        state.Options.SelectedMeasures);
                }
            }

            var expectedAllPatientIds = scenarioConfig.PatientIds;
            var expectedReportEntryPatientIds = expectedAllPatientIds.ToList();
            IReadOnlyCollection<string> expectedManifestPatientListIds = expectedAllPatientIds;

            await validationHelper.InitializeArtifactsAsync();
            await validationHelper.InitializeCategoriesAsync();

            var measureLoader = new MeasureLoader(measureEvalClient, sdkValidationClient, output, scenarioConfig);
            await measureLoader.LoadAllAsync();
            var measureIds = measureLoader.MeasureIds;
            if (measureIds.Count == 0)
                throw new InvalidOperationException("MeasureLoader did not produce any MeasureIds");
            var measureId = measureIds[0];

            // The facility id and the NHSN organization id are the id allocated at
            // start. A numeric-only id is not one an existing facility or an ongoing
            // run already uses.
            var facilityId = RequireOrganizationId(state);
            state.FacilityId = facilityId;
            var abortRegistry = _hostServices.GetService<IPipelineAbortRegistry>();

            // Success-path quiesce sets the facility abort while it still holds this gate.
            // Clear only after this run owns the facility, so another caller for the same
            // facility id cannot drop that flag while this run is still quiescing.
            using var facilitySetupLock = await AcquireFacilityAndClearStaleAbortAsync(
                facilityId,
                abortRegistry,
                output,
                message => output.WriteLine(message),
                cancellationToken);

            // Finalize manifest metadata now that we have measure IDs and query plan.
            if (generationManifest != null)
            {
                generationManifest.MeasureIds = measureIds;
                generationManifest.AcquiredResourceTypes = QueryPlanDefaults.GetAcquiredResourceTypes(effectiveQueryPlan);
                generationManifest.ParameterQueryResourceTypes = QueryPlanDefaults.GetParameterQueryResourceTypes(effectiveQueryPlan);
                if (scenarioConfig.MeasureBundleJsons.Count == 0)
                    throw new InvalidOperationException("Measure bundle JSON is required.");
                generationManifest.CqlReferencedResourceTypes =
                    CqlResourceTypeExtractor.ExtractReachableFromBundleJsons(scenarioConfig.MeasureBundleJsons);
                generationManifest.IncludePatientAggregatorOrganizationResource = _includePatientAggregatorOrganizationResource;
                output.WriteLine($"[Manifest] IncludePatientAggregatorOrganizationResource={_includePatientAggregatorOrganizationResource} (source={_includePatientAggregatorOrganizationResourceSource})");

                // Persist a lightweight manifest snapshot for the UI.
                await _orchestrator.WriteDomainAsync(state.RunId, "generationManifest", generationManifest.ToSnapshot(), cancellationToken);
            }

            var facilityClient = services.GetRequiredService<IFacilityServiceClient>();

            if (state.Options.EnableDmrp)
            {
                // Use the dQM ID as a synthetic NHSN-facing name, matching Backend E2E. Measure
                // mappings are unique by name across the stack, so using a real NHSN name such as
                // HOB for every scenario would overwrite other runs' mappings and curated QA mappings.
                // Mock enrollment must use this same name so Tenant can resolve it to the loaded dQM.
                var nhsnMeasure = GetDmrpMeasureName(measureId);
                const string component = "MSC";

                var mappingId = await FacilitySetupHelper.EnsureDmrpMeasureMappingAsync(
                    dmrpClient,
                    output,
                    nhsnMeasure,
                    measureId,
                    Frequency.Monthly,
                    cancellationToken);

                var reportingPeriods = FacilitySetupHelper.GetDmrpReportingPeriods();
                var seededDmrpEntries = new List<object>();

                var dmrpStatus = await FacilitySetupHelper.GetDmrpStatusAsync(dmrpClient, output, cancellationToken);

                if (dmrpStatus.MockDmrpEnabled)
                {
                    // Tenant writes a facility's schedule through to the mock as enrollment, so saving the
                    // facility scheduled for the dQM is what enrolls it, the same as saving the Admin UI form.
                    // Seeding the mock here and then saving the facility with no schedule would un-enroll it.
                    // cleanupMockDmrpEntries stays false on purpose: the entries live as long as the facility,
                    // and its teardown (a Tenant hard delete) clears them. Deleting them at the end of the run
                    // would leave a facility Link still has enrolled with no enrollment in the mock.
                    state.AutomationCreatedFacility = await FacilitySetupHelper.EnsureDmrpFacilityWithScheduleAsync(
                        facilityClient,
                        output,
                        facilityId,
                        [measureId],
                        cancellationToken,
                        state.Options.VendorName,
                        state.Options.HonorExplicitFacilityPieces,
                        onCreated: async () =>
                        {
                            state.AutomationCreatedFacility = true;
                            await callbacks.PersistOwnership();
                        });

                    foreach (var (month, year) in reportingPeriods)
                    {
                        seededDmrpEntries.AddRange(await ReadMockDmrpEntriesAsync(mockDmrpClient!,
                                                                                  facilityId,
                                                                                  month,
                                                                                  year,
                                                                                  cancellationToken));
                    }
                }
                else
                {
                    // Start from a clean mock enrollment for this NHSN organization.
                    // Facility-scoped cleanup is intentionally used instead of the global endpoint.
                    cleanupMockDmrpEntries = true;

                    await DeleteMockDmrpEntriesAsync(
                        mockDmrpClient!,
                        facilityId,
                        cancellationToken);

                    foreach (var (month, year) in reportingPeriods)
                    {
                        var created = await mockDmrpClient!.CreateEntryAsync(
                            new MockDmrpEntryRequest
                            {
                                FacilityId = facilityId,
                                Component = component,
                                Measure = nhsnMeasure,
                                ReportingMonth = month,
                                ReportingYear = year,
                                IsReporting = "Y"
                            },
                            cancellationToken);

                        if (!created.IsSuccessStatusCode || created.Body is null)
                        {
                            throw new InvalidOperationException(
                                $"Failed to seed MockDmrpApi entry. " +
                                $"HTTP {created.StatusCode}. Response: {created.RawBody}");
                        }

                        var seeded = created.Body;

                        seededDmrpEntries.Add(new
                        {
                            seeded.Id,
                            FacilityId = facilityId,
                            Component = component,
                            Measure = nhsnMeasure,
                            ReportingMonth = month,
                            ReportingYear = year,
                            IsReporting = "Y"
                        });

                        output.WriteLine(
                            $"Seeded MockDmrpApi enrollment '{seeded.Id}': " +
                            $"{facilityId}, {component}/{nhsnMeasure}, {month}/{year}.");
                    }

                    // Tenant refuses refresh for a facility it does not know, so create the
                    // facility first with an empty DMRP-derived schedule.
                    state.AutomationCreatedFacility = await FacilitySetupHelper.EnsureEmptyDmrpFacilityAsync(
                        facilityClient,
                        output,
                        facilityId,
                        cancellationToken,
                        state.Options.VendorName,
                        state.Options.HonorExplicitFacilityPieces,
                        onCreated: async () =>
                        {
                            state.AutomationCreatedFacility = true;
                            await callbacks.PersistOwnership();
                        });
                }

                if (!state.AutomationCreatedFacility)
                    await callbacks.PersistRunSummary();

                // Force Tenant through the real DMRP client for every period we seeded.
                foreach (var (month, year) in reportingPeriods)
                {
                    var refreshed = await dmrpClient.GetFacilityReportingPlansForFacilityAsync(
                        facilityId,
                        month: month,
                        year: year,
                        isReporting: true,
                        refresh: true,
                        cancellationToken: cancellationToken);

                    if (!refreshed.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException(
                            $"Failed to refresh DMRP reporting plans for facility " +
                            $"'{facilityId}' for {month}/{year}. " +
                            $"HTTP {refreshed.StatusCode}: {refreshed.RawBody ?? "(no body)"}");
                    }

                    var plans = refreshed.Body ?? [];

                    if (plans.Count == 0)
                    {
                        throw new InvalidOperationException(
                            $"Tenant refreshed DMRP for facility '{facilityId}' " +
                            $"for {month}/{year}, but no reporting plans were returned.");
                    }

                    if (!plans.Any(p =>
                            string.Equals(
                                p.MeasureMappingId,
                                mappingId,
                                StringComparison.Ordinal)))
                    {
                        throw new InvalidOperationException(
                            $"Tenant refreshed DMRP for facility '{facilityId}' " +
                            $"for {month}/{year}, but the expected mapping " +
                            $"'{mappingId}' was not present.");
                    }

                    output.WriteLine(
                        $"Verified Tenant DMRP enrollment for '{facilityId}' " +
                        $"for {month}/{year}.");
                }

                // The reporting plans now exist. Re-save the facility so DmrpFacilityOperations derives
                // ScheduledReports from them. Not with the write-through: the save that enrolled the facility
                // already derived its schedule, and saving it again with no schedule would un-enroll it.
                if (!dmrpStatus.MockDmrpEnabled)
                {
                    await FacilitySetupHelper.RefreshDmrpDerivedScheduleAsync(
                        facilityClient,
                        output,
                        facilityId,
                        cancellationToken,
                        state.Options.VendorName,
                        state.Options.HonorExplicitFacilityPieces);
                }

                pipelineDataReader.InvalidateCache();

                var dmrpFacility = await pipelineDataReader.GetFacilityAsync(facilityId);

                if (dmrpFacility == null)
                {
                    throw new InvalidOperationException(
                        $"Facility '{facilityId}' could not be read after applying the DMRP-derived schedule.");
                }

                await _orchestrator.WriteDomainAsync(
                    state.RunId,
                    "dmrp",
                    new
                    {
                        Enabled = true,
                        NhsnOrganizationId = facilityId,

                        Enrollment = new
                        {
                            Component = component,
                            NhsnMeasure = nhsnMeasure,
                            DqmMeasureId = measureId,
                            MeasureMappingId = mappingId,
                            Frequency = Frequency.Monthly.ToString(),

                            ReportingPeriods = reportingPeriods
                                .Select(p => new
                                {
                                    p.Month,
                                    p.Year
                                })
                                .ToList(),

                            SeededEntries = seededDmrpEntries
                        },

                        Tenant = new
                        {
                            RefreshCompleted = true,
                            DerivedScheduleApplied = true,

                            ScheduledReports = new
                            {
                                Daily = dmrpFacility.ScheduledReports?.Daily ?? [],
                                Weekly = dmrpFacility.ScheduledReports?.Weekly ?? [],
                                Monthly = dmrpFacility.ScheduledReports?.Monthly ?? []
                            }
                        }
                    },
                    cancellationToken);
            }
            else
            {
                state.AutomationCreatedFacility = await FacilitySetupHelper.EnsureFacilityAsync(
                    facilityClient,
                    dmrpClient,
                    output,
                    facilityId,
                    measureIds,
                    cancellationToken,
                    state.Options.VendorName,
                    state.Options.HonorExplicitFacilityPieces,
                    onCreated: async () =>
                    {
                        state.AutomationCreatedFacility = true;
                        await callbacks.PersistOwnership();
                    });
                if (!state.AutomationCreatedFacility)
                    await callbacks.PersistRunSummary();
            }

            var normalizationSetup = await EnsureNormalizationFromSuiteAsync(
                services.GetRequiredService<INormalizationServiceClient>(),
                output, facilityId, state.Options.NormalizationSuiteId, cancellationToken, normalizationResolution, patientIds);
            normalizationResolution = normalizationSetup.Resolution;
            var runtimeNormalizationSequences = normalizationSetup.RuntimeSequences;
            var ehrDescription = effectiveQueryPlan.EhrDescription;
            if (string.IsNullOrWhiteSpace(ehrDescription))
            {
                ehrDescription = honorFacilityPieces
                    ? state.Options.VendorName ?? string.Empty
                    : "Epic";
            }

            await FacilitySetupHelper.EnsureQueryPlansAsync(
                services.GetRequiredService<IDataAcquisitionServiceClient>(),
                output, facilityId, measureIds, ehrDescription, queryPlanInput);
            await FacilitySetupHelper.EnsureQueryConfigAsync(
                services.GetRequiredService<IDataAcquisitionServiceClient>(),
                services.GetRequiredService<AutomationConfig>(),
                output, facilityId,
                concurrencyOverride: state.Options.Concurrency);
            await EnsureOrganizationLocationConfigurationFromTemplateAsync(
                services.GetRequiredService<IDataAcquisitionServiceClient>(),
                output,
                facilityId,
                organizationResourceMapTemplate,
                cancellationToken);
            await FacilitySetupHelper.EnsureQueryDispatchConfigAsync(
                services.GetRequiredService<IQueryDispatchServiceClient>(),
                output,
                facilityId);
            await WriteOrganizationLocationMappingStatusAsync(
                services.GetRequiredService<IDataAcquisitionServiceClient>(),
                output,
                facilityId,
                cancellationToken);

            // Census config + FHIR list config are required so the Census service accepts the
            // explicit PatientListsAcquired snapshots this workflow publishes (ProcessList
            // rejects facilities without a census config).
            //
            // For Automation runs, disable the background census Quartz job for all report
            // methods. The automation workflow drives patient-list ingestion explicitly when
            // needed, while the scheduled background job can attempt to read non-existent
            // synthetic FHIR List resources (census-{facility}-...) and emit noisy
            // DataAcquisition "Error retrieving patient list" exceptions that do not represent
            // true pipeline failures.
            var enableBackgroundCensusJobs = false;
            await FacilitySetupHelper.EnsureCensusConfigAsync(
                services.GetRequiredService<ICensusServiceClient>(),
                output,
                facilityId,
                enabled: enableBackgroundCensusJobs);
            await FacilitySetupHelper.EnsureFhirListConfigAsync(
                services.GetRequiredService<IDataAcquisitionServiceClient>(),
                services.GetRequiredService<AutomationConfig>(),
                output,
                facilityId);

            Frequency? scheduledRunFrequency = null;
            string reportId;
            string normalizationEvidenceReportId;
            if (isLiveSimulation)
            {
                var scheduledWorkflowState = await InvokeAfterClearingStaleFacilityAbortAsync(
                    abortRegistry,
                    facilityId,
                    output,
                    ct => ExecuteLiveScheduledReportWorkflowAsync(
                        state,
                        callbacks,
                        reportHelper,
                        output,
                        facilityId,
                        measureIds,
                        scenarioConfig,
                        patientIds,
                        ParallelRunSafety.PatientIdsAfterIsolate(importedPatients),
                        profilesAlignedToPatientIds ?? generationManifest?.Profiles ?? state.Options.PatientProfiles,
                        generationManifest,
                        fhirDataLoader,
                        generationConfig,
                        generationRequirementsPlan,
                        acquisitionSimulation,
                        abortRegistry,
                        ct),
                    cancellationToken);

                reportId = scheduledWorkflowState.ReportTrackingId;
                normalizationEvidenceReportId = reportId;
                scheduledRunFrequency = scheduledWorkflowState.Frequency;
                MergeLiveManifestPatients(generationManifest, patientIds, scenarioConfig);
                // Live scheduled reports are census-driven. Expected ABS / inclusion is
                // patients who were admitted AND the predictor says they qualify — not
                // everyone appended to the generation manifest (pool-only Generate).
                expectedSubmittedPatientIds = _liveInjector.GetState(state.RunId).ExpectedPopulation.ToList();
                expectedReportEntryPatientIds = expectedSubmittedPatientIds.ToList();
                lock (state.Sync)
                    state.LiveExpectedPopulation = expectedSubmittedPatientIds;
            }
            else if (usesScheduledWorkflow)
            {
                var scheduledWorkflowState = await InvokeAfterClearingStaleFacilityAbortAsync(
                    abortRegistry,
                    facilityId,
                    output,
                    ct => ExecuteScheduledReportWorkflowAsync(
                        reportHelper,
                        output,
                        facilityId,
                        measureIds,
                        state.Options.SelectedMeasures,
                        scenarioConfig,
                        patientIds,
                        profilesAlignedToPatientIds ?? generationManifest?.Profiles ?? state.Options.PatientProfiles,
                        abortRegistry,
                        ct),
                    cancellationToken);

                reportId = scheduledWorkflowState.ReportTrackingId;
                normalizationEvidenceReportId = reportId;
                scheduledRunFrequency = scheduledWorkflowState.Frequency;
            }
            else
            {
                reportId = await reportHelper.GenerateReportAsync(facilityId, measureIds, scenarioConfig);
                normalizationEvidenceReportId = reportId;
            }
            lock (state.Sync)
            {
                state.ReportId = reportId;
            }

            // Register with orchestrator so store-backed pollers start automatically.
            await _orchestrator.RegisterRunAsync(state.RunId, facilityId, reportId, scenarioConfig.IsMetricsRun);

            var diagnosticsPollInterval = AutomationRunPollingPolicy.DiagnosticsInterval(
                scenarioConfig.IsMetricsRun,
                scenarioConfig.PatientIds.Count);

            using var healthClient = services.GetRequiredService<IHttpClientFactory>()
                .CreateClient();

            healthClient.Timeout = TimeSpan.FromSeconds(5);

            IBackgroundMonitorProbe? CreateServiceHealthProbe()
            {
                if (_monitoredServiceHealthUrls.Count == 0)
                    return null;

                var monitoredServices = _monitoredServiceHealthUrls
                    .Select(service => new MonitoredService(
                        service.Name,
                        ct => CheckHealthAsync(healthClient, service.Url, ct)))
                    .ToList();

                return new ServiceHealthProbe(
                    monitoredServices,
                    _serviceHealthInterval,
                    _serviceOutageThreshold);
            }

            // Preserve service health history across the initial and regenerated reports.
            var serviceHealthProbe = CreateServiceHealthProbe();

            await using (var diagnostics = new BackgroundDiagnosticsMonitor(
                output,
                lokiScraper,
                _automationConfig,
                kafkaConnection: services.GetRequiredService<KafkaConnection>(),
                expectedPatientCount: scenarioConfig.PatientIds.Count,
                pollInterval: diagnosticsPollInterval,
                forwardInternalLogsToOutput: true,
                pipelineReader: services.GetRequiredService<PipelineDataReader>(),
                scrapeNormalizationResourceTypes: AutomationRunPollingPolicy.ScrapeNormalizationResourceTypes(scenarioConfig.IsMetricsRun),
                serviceHealthProbe: serviceHealthProbe))
            {
                await diagnostics.StartAsync(facilityId, reportId);
                var submitted = await reportHelper.CheckSubmissionStatusAsync(
                    reportId, scenarioConfig, diagnostics, cancellationToken);

                await diagnostics.StopAsync();

                if (diagnostics.ServiceHealthFailureMessage is { } healthFailure)
                {
                    throw new InvalidOperationException(
                        $"Report {reportId} failed: {healthFailure}");
                }

                if (!submitted)
                {
                    throw new InvalidOperationException(
                        $"Expected report with id {reportId} to be submitted but it was not.");
                }
            }

            if (usesScheduledWorkflow)
            {
                // Scheduled runs can report Submitted before all entry-level states have
                // reached terminal values. Wait for terminal completion before snapshots
                // and validators run. This wait is synchronization only; expected sets
                // remain prediction-driven and are not overwritten from terminal-state output.
                var terminalState = await reportHelper.WaitForTerminalReportStateAsync(
                    reportId,
                    allowEntrylessTerminal: expectedSubmittedPatientIds.Count == 0,
                    cancellationToken: cancellationToken);

                if (isLiveSimulation)
                {
                    await _liveInjector.RecordActualPopulationAsync(
                        state.RunId,
                        terminalState.SubmittedPatientIds.Count > 0
                            ? terminalState.SubmittedPatientIds
                            : terminalState.EntryPatientIds,
                        expectedSubmittedPatientIds,
                        cancellationToken);
                    var liveDiagnostics = _liveInjector.GetDiagnostics(state.RunId);
                    output.WriteLine(
                        $"Live inclusion: expected={liveDiagnostics.ExpectedPopulation.Count}, " +
                        $"actual={liveDiagnostics.ActualPopulation.Count}, " +
                        $"missing={liveDiagnostics.MissingFromReport.Count}, " +
                        $"unexpected={liveDiagnostics.UnexpectedInReport.Count}, " +
                        $"passed={liveDiagnostics.InclusionPassed}.");
                }

                // Refresh cached reads after the terminal-state wait so downstream
                // snapshots/validators see committed entry statuses.
                pipelineDataReader.InvalidateCache();
            }

            // Scope ABS prediction to the same submitted-patient truth used by validators.
            // This prevents dashboard/manifest prediction from counting non-submitted
            // patients (e.g., scheduled cohorts outside report inclusion).
            if (usesScheduledWorkflow)
            {
                expectedReportEntryPatientIds = expectedSubmittedPatientIds.ToList();
            }

            // Manifest patient-list entries are report-entry scoped in Report service.
            // Adhoc runs create report entries from the full scenario patient set, while
            // scheduled/regenerate runs can scope report entries to the scheduled
            // participant set. Keep manifest-list expectations aligned to that mode-specific
            // report-entry scope; patient artifact file expectations remain
            // submission-prediction scoped.
            expectedManifestPatientListIds = usesScheduledWorkflow
                ? expectedReportEntryPatientIds
                : expectedAllPatientIds;

            if (generationManifest != null)
            {
                generationManifest.ExpectedAbsPatientIdsOverride =
                    new HashSet<string>(expectedSubmittedPatientIds, StringComparer.Ordinal);

                // Persist the submitted-patient override before validators run so the
                // dashboard reflects prediction scope even when a later validator fails.
                await _orchestrator.WriteDomainAsync(state.RunId, "generationManifest", generationManifest.ToSnapshot(), cancellationToken);
            }

            // RegenerateReport: the first report is just a prerequisite.
            // Now trigger regeneration and track the *new* report through the full pipeline.
            if (state.Options.ReportMethod == ReportMethod.RegenerateReport)
            {
                output.WriteLine("---------------------------------------------------------------");
                output.WriteLine("Initial report submitted. Beginning REGENERATION phase...");
                output.WriteLine("---------------------------------------------------------------");

                // Flush stale domain data so the regenerated report starts fresh.
                pipelineDataReader.InvalidateCache();

                var originalReportId = reportId;
                var regeneratedReportId = await reportHelper.RegenerateReportAsync(facilityId, reportId, scenarioConfig.IsMetricsRun);
                reportId = regeneratedReportId;
                normalizationEvidenceReportId = originalReportId;
                lock (state.Sync)
                {
                    state.ReportId = reportId;
                }

                // Re-register the run with the new report ID so pollers track the regenerated report.
                await _orchestrator.UpdateRunAsync(state.RunId, facilityId, reportId, cancellationToken);
                await callbacks.PersistRunSummary();

                output.WriteLine($"Tracking regenerated report: {reportId}");

                await using var regenDiagnostics = new BackgroundDiagnosticsMonitor(
                    output,
                    lokiScraper,
                    _automationConfig,
                    kafkaConnection: services.GetRequiredService<KafkaConnection>(),
                    expectedPatientCount: scenarioConfig.PatientIds.Count,
                    pollInterval: diagnosticsPollInterval,
                    forwardInternalLogsToOutput: true,
                    pipelineReader: services.GetRequiredService<PipelineDataReader>(),
                    expectsDataAcquisition: false,
                    scrapeNormalizationResourceTypes: AutomationRunPollingPolicy.ScrapeNormalizationResourceTypes(scenarioConfig.IsMetricsRun),
                    serviceHealthProbe: serviceHealthProbe);

                await regenDiagnostics.StartAsync(facilityId, reportId);

                var regenSubmitted = await reportHelper.CheckSubmissionStatusAsync(
                    reportId, scenarioConfig, regenDiagnostics, cancellationToken);

                await regenDiagnostics.StopAsync();

                if (regenDiagnostics.ServiceHealthFailureMessage is { } healthFailure)
                {
                    throw new InvalidOperationException(
                        $"Regenerated report {reportId} failed: {healthFailure}");
                }

                if (!regenSubmitted)
                {
                    throw new InvalidOperationException(
                        $"Expected regenerated report with id {reportId} to be submitted but it was not.");
                }

                output.WriteLine("Regenerated report submitted successfully.");
            }

            await TryPublishNormalizationEvidenceAsync(
                state.RunId,
                output,
                lokiScraper,
                facilityId,
                normalizationEvidenceReportId,
                normalizationResolution,
                runtimeNormalizationSequences,
                generationManifest,
                state.StartedAt ?? state.CreatedAt,
                scenarioConfig.LokiScrapeWindow,
                cancellationToken);

            await pipelineSnapshot.WriteFullSnapshotAsync(
                output,
                facilityId,
                reportId,
                BuildNormalizationSuiteSnapshot(normalizationResolution));

            // External names are checked and that package is released before the
            // internal ZIP is downloaded. Holding both expanded packages is what
            // exhausted the process on a large census.
            await using (var externalPackage = await reportHelper.DownloadReportAsync(
                facilityId, reportId, scenarioConfig, cancellationToken: cancellationToken))
            {
                output.WriteLine($"External manifest suppression (ExternalBlobStorage:SuppressManifest) = {_suppressExternalManifest}.");

                if (!externalPackage.TryMatchEntry("manifest.ndjson", out var manifestKey))
                {
                    if (_suppressExternalManifest)
                    {
                        output.WriteLine("manifest.ndjson is not present in external submission package because ExternalBlobStorage:SuppressManifest=true; continuing.");
                    }
                    else
                    {
                        throw new InvalidOperationException("Expected report to include manifest.ndjson but it was not");
                    }
                }
                else if (!string.Equals(manifestKey, "manifest.ndjson", StringComparison.Ordinal))
                {
                    output.WriteLine($"Found external manifest using flattened name '{manifestKey}'.");
                }

                foreach (var patientId in expectedSubmittedPatientIds)
                {
                    var expectedPatientFile = $"patient-{patientId}.ndjson";
                    if (!externalPackage.TryMatchEntry(expectedPatientFile, out var patientFileKey))
                        throw new InvalidOperationException($"Expected report to include patient-{patientId}.ndjson but it was not");

                    if (!string.Equals(patientFileKey, expectedPatientFile, StringComparison.Ordinal))
                        output.WriteLine($"Found external patient file using flattened name '{patientFileKey}'.");
                }
            }

            await using var internalPackage = await reportHelper.DownloadReportAsync(
                facilityId, reportId, scenarioConfig, external: false, cancellationToken: cancellationToken);

            output.WriteLine($"[ABS] OperationOutcome writer={(_operationOutcomeExpectations.ValidationWritesPreQualOperationOutcomeWhenInvalid ? "on" : "off")}; expected only for FailedValidation patients ({_operationOutcomeExpectationSource}).");

            // Capture a lightweight ABS upload snapshot for the manifest detail page.
            try
            {
                var absSnapshot = AbsUploadSnapshot.Build(internalPackage);
                await _orchestrator.WriteDomainAsync(state.RunId, "absUpload", absSnapshot, cancellationToken);
            }
            catch (Exception absEx)
            {
                output.WriteLine($"[WARN] Failed to build/store ABS upload snapshot: {absEx.Message}");
            }

            // Persist ABS export locator snapshot metadata so diagnostics export can
            // locate and re-download ABS artifacts later without storing raw ABS file
            // contents or full payloads in snapshot storage.
            // Best-effort: a persistence failure must not abort the run.
            try
            {
                var absExportLocator = AbsExportLocatorSnapshot.Build(facilityId, reportId, internalPackage);
                await _orchestrator.WriteDomainAsync(state.RunId, "absExportLocator", absExportLocator, cancellationToken);
            }
            catch (Exception absFilesEx)
            {
                output.WriteLine($"[WARN] Failed to persist ABS export locator metadata: {absFilesEx.Message}");
            }

            // Flush stale cache from diagnostics polling so validators read authoritative data.
            pipelineDataReader.InvalidateCache();

            // Regeneration reuses prior data acquisition — no new DA logs exist for the regenerated report.
            var expectDataAcquisitionData = state.Options.ReportMethod != ReportMethod.RegenerateReport;

            // Pipeline-built manifest already has all metadata; no need to re-parse bundles.

            // Failures are collected and re-thrown together once every validator has run — see
            // ValidatorRunner for why failing on the first one destroyed the evidence needed to
            // localise a discrepancy. Results are persisted after each validator so partial results
            // stay visible in the dashboard even when a later validator fails.
            var validatorRunner = new ValidatorRunner((results, ct) =>
                _orchestrator.WriteDomainAsync(state.RunId, "validatorResults", results, ct));

            Task RunValidator(string name, Func<Task> action) =>
                validatorRunner.RunAsync(name, action, cancellationToken);

            await RunValidator("REPORT INTERNAL ABS MANIFEST VALIDATION", () =>
                reportAbsValidator.ValidateAllAsync(
                    internalPackage,
                    expectedSubmittedPatientIds,
                    measureIds,
                    scenarioConfig.StartDate,
                    scenarioConfig.EndDate,
                    facilityId,
                    reportId,
                    generatedBundles: null,
                    expectedManifestPatientListIds: expectedManifestPatientListIds,
                    expectDataAcquisitionData: expectDataAcquisitionData,
                    manifest: generationManifest,
                    operationOutcomeExpectations: _operationOutcomeExpectations));

            // The ABS manifest validator overwrites any generation-time OperationOutcome
            // count from ReportEntry.ReportingStatus (one OO per FailedValidation patient
            // when the writer flag is on). Re-persist the snapshot so the Runs dashboard
            // shows the final, fully-enriched predictions rather than the pre-validation
            // snapshot taken at line ~506.
            if (generationManifest != null)
            {
                await _orchestrator.WriteDomainAsync(state.RunId, "generationManifest", generationManifest.ToSnapshot(), cancellationToken);
            }

            if (isLiveSimulation)
            {
                await RunValidator("LIVE INCLUSION VALIDATION", () =>
                {
                    var diagnostics = _liveInjector.GetDiagnostics(state.RunId);
                    if (diagnostics.InclusionPassed == false)
                    {
                        throw new InvalidOperationException(
                            "Live report inclusion does not match the final report. " +
                            $"Missing: [{string.Join(", ", diagnostics.MissingFromReport)}]. " +
                            $"Unexpected: [{string.Join(", ", diagnostics.UnexpectedInReport)}].");
                    }

                    output.WriteLine("Live inclusion validation passed.");
                    return Task.CompletedTask;
                });
            }

            await RunValidator("REPORT DATABASE VALIDATION", () =>
                reportValidator.ValidateAllAsync(
                    facilityId,
                    reportId,
                    measureIds,
                    expectedReportEntryPatientIds,
                    expectedFrequency: state.Options.ReportMethod == ReportMethod.ScheduledReport
                        ? (scheduledRunFrequency ?? throw new InvalidOperationException("Scheduled run frequency was not captured from scheduled workflow state."))
                        : Frequency.Adhoc,
                    expectedAdHocType: state.Options.ReportMethod == ReportMethod.ScheduledReport ? null : "Manual",
                    expectedSubmittedPatientIds: expectedSubmittedPatientIds,
                    manifest: generationManifest));

            await RunValidator("DATA ACQUISITION DATABASE VALIDATION", () =>
                dataAcqValidator.ValidateAllAsync(
                    facilityId,
                    reportId,
                    measureIds[0],
                    state.Options.ReportMethod == ReportMethod.ScheduledReport
                        ? expectedReportEntryPatientIds
                        : expectedAllPatientIds,
                    expectDataAcquisitionData: expectDataAcquisitionData,
                    expectLocationResources: expectLocationResources,
                    expectEncounterResources: expectEncounterResources,
                    manifest: generationManifest));

            await RunValidator("NORMALIZATION DATABASE VALIDATION", () =>
                normalizationValidator.ValidateAllAsync(facilityId));

            var evidenceRequiredResourceTypes = normalizationResolution.Sequences
                .SelectMany(s => s.Operations)
                .SelectMany(s => s.Operation.ResourceTypes)
                .Concat(normalizationResolution.StandaloneOperations.SelectMany(o => o.ResourceTypes))
                .Where(rt => !string.IsNullOrWhiteSpace(rt))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var runScopeFilters = new List<string> { facilityId, normalizationEvidenceReportId };
            var acquiredResourceTypesForEvidence = QueryPlanDefaults.GetAcquiredResourceTypes(effectiveQueryPlan);

            Task<List<string>> QueryNormalizationSummaryLogsAsync(TimeSpan lookback, CancellationToken queryToken)
                => QueryNormalizationSummaryLinesAsync(
                    lokiScraper,
                    output,
                    runScopeFilters,
                    evidenceRequiredResourceTypes,
                    state.StartedAt ?? state.CreatedAt,
                    lookback,
                    queryToken);

            async Task PersistNormalizationEvidenceAsync(NormalizationEvidenceSnapshot evidence, CancellationToken ct)
            {
                try
                {
                    await _orchestrator.WriteDomainAsync(
                        state.RunId,
                        NormalizationEvidenceSnapshot.Domain,
                        RunHistorySlim.SlimNormalizationEvidence(evidence),
                        ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    output.WriteLine($"[Normalization Suite] Failed to persist evidence snapshot: {ex.Message}");
                    output.WriteLine("[Normalization Suite] Suite validation continues with the collected Loki lines. The snapshot write does not fail the suite.");
                }
            }

            var hslocMapEnabled = runtimeNormalizationSequences.Any(s =>
                string.Equals(s.OperationType, HslocMappingDefaults.OperationType, StringComparison.OrdinalIgnoreCase)
                && string.Equals(s.ResourceType, "Location", StringComparison.OrdinalIgnoreCase));
            var hslocSettleTimeout = hslocMapEnabled ? TimeSpan.FromSeconds(90) : TimeSpan.Zero;

            await RunValidator("NORMALIZATION SUITE APPLICATION VALIDATION", async () =>
            {
                var deadline = hslocMapEnabled
                    ? DateTimeOffset.UtcNow.Add(hslocSettleTimeout)
                    : DateTimeOffset.UtcNow;
                while (true)
                {
                    var normalizationSummaryLogs = await LokiEvidenceQuery.CollectWithRetryAsync(
                        scenarioConfig.LokiScrapeWindow,
                        evidenceRequiredResourceTypes,
                        acquiredResourceTypesForEvidence,
                        (lookback, queryToken) => QueryNormalizationSummaryLogsAsync(lookback, queryToken),
                        (delay, ct) => Task.Delay(delay, ct),
                        output,
                        cancellationToken,
                        coverageNow: () => LokiEvidenceQuery.CoverageSince(
                            state.StartedAt ?? state.CreatedAt,
                            DateTimeOffset.UtcNow));
                    output.WriteLine($"[Normalization Suite] Collected {normalizationSummaryLogs.Count} normalization summary log line(s) for evidence validation.");

                    var normalizationEvidence = NormalizationDiagnosticsWriter.Build(
                        normalizationResolution,
                        runtimeNormalizationSequences,
                        normalizationSummaryLogs);
                    NormalizationEvidenceRunContext.Apply(
                        normalizationEvidence,
                        generationManifest,
                        generationManifest?.NormalizationSuiteAppliedToGenerator == true);
                    NormalizationDiagnosticsWriter.WriteInventory(output, normalizationEvidence);
                    await PersistNormalizationEvidenceAsync(normalizationEvidence, cancellationToken);

                    try
                    {
                        await normalizationSuiteApplicationValidator.ValidateAllAsync(
                            internalPackage, normalizationResolution, normalizationSummaryLogs);
                        return;
                    }
                    catch (InvalidOperationException ex) when (hslocMapEnabled && DateTimeOffset.UtcNow < deadline)
                    {
                        output.WriteLine($"[Normalization Suite] HSLOCMap Loki evidence not ready ({ex.Message}). Retrying scrape.");
                        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
                    }
                }
            });

            await RunValidator("HSLOC MAPPING RUN VALIDATION", () =>
                hslocMappingRunValidator.ValidateAllAsync(
                    facilityId, hslocMapEnabled, patientIds, cancellationToken, hslocSettleTimeout));

            if (state.Options.EnableDmrp)
            {
                await RunValidator("TENANT DATABASE VALIDATION", () =>
                    tenantValidator.ValidateAllAsync(
                        facilityId,
                        expectedDaily: [],
                        expectedWeekly: [],
                        expectedMonthly: [measureId]));
            }
            else
            {
                await RunValidator("TENANT DATABASE VALIDATION", () =>
                    tenantValidator.ValidateAllAsync(
                        facilityId,
                        measureId));
            }

            await RunValidator("VALIDATION RESULTS (API)", () =>
                validationResultsValidator.ValidateAllAsync(
                    facilityId, reportId, expectedAllPatientIds, scenarioConfig.LokiScrapeWindow, cancellationToken));

            if (vaasValidator != null && vaasConfiguration != null)
            {
                await RunValidator("VAAS RUBRIC VALIDATION", async () =>
                {
                    var evidence = new VaasEvidenceSnapshot
                    {
                        FacilityId = facilityId,
                        ReportId = reportId,
                        Configuration = vaasConfiguration
                    };

                    try
                    {
                        var reportEntries =
                            await pipelineDataReader
                                .GetReportEntriesWithMeasureReportsAsync(
                                    Guid.Parse(reportId),
                                    cancellationToken);

                        var seenPatients = new HashSet<string>(
                            StringComparer.Ordinal);

                        foreach (var entry in reportEntries)
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            if (string.IsNullOrWhiteSpace(entry.PatientId))
                            {
                                throw new InvalidOperationException(
                                    "A report entry is missing its patient ID.");
                            }

                            if (!seenPatients.Add(entry.PatientId))
                            {
                                throw new InvalidOperationException(
                                    $"Duplicate report entry for patient " +
                                    $"'{entry.PatientId}'.");
                            }

                            switch (entry.ReportingStatus)
                            {
                                case "PassedValidation":
                                    evidence.ExpectedPatientOutcomes.Add(
                                        entry.PatientId, true);
                                    break;

                                case "FailedValidation":
                                    evidence.ExpectedPatientOutcomes.Add(
                                        entry.PatientId, false);
                                    break;

                                case "NotReportable":
                                    break;

                                default:
                                    throw new InvalidOperationException(
                                        $"Patient '{entry.PatientId}' has an " +
                                        $"unexpected reporting status " +
                                        $"'{entry.ReportingStatus}'.");
                            }
                        }

                        if (!seenPatients.SetEquals(expectedReportEntryPatientIds))
                        {
                            throw new InvalidOperationException(
                                "Report entry patient IDs do not match the " +
                                "expected report patient population.");
                        }

                        output.WriteLine(
                            $"VAAS VALIDATION: " +
                            $"{evidence.ExpectedPatientOutcomes.Count} patients " +
                            $"require rubric execution evidence.");

                        await vaasValidator.ValidateReportResultsAsync(
                            facilityId,
                            reportId,
                            vaasConfiguration,
                            evidence.ExpectedPatientOutcomes,
                            cancellationToken,
                            captureEvidence: results =>
                                evidence.Results = results.ToList());

                        evidence.Outcome = "Passed";
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        evidence.Outcome = "Failed";
                        evidence.Error = ex.Message;

                        output.WriteLine(
                            $"VAAS VALIDATION: Failed. {ex.Message}");

                        throw;
                    }
                    finally
                    {
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            evidence.CompletedAt = DateTimeOffset.UtcNow;

                            try
                            {
                                await _orchestrator.WriteDomainAsync(
                                    state.RunId,
                                    "vaas",
                                    evidence,
                                    cancellationToken);
                            }
                            catch (Exception ex)
                                when (!cancellationToken.IsCancellationRequested)
                            {
                                output.WriteLine(
                                    $"VAAS VALIDATION: Unable to persist " +
                                    $"rubric evidence. {ex.Message}");

                                if (evidence.Outcome == "Passed")
                                {
                                    throw;
                                }
                            }
                        }
                    }
                });
            }

            validatorResults = validatorRunner.Results;

            // A failed validator leaves this run's data in place.
            validatorRunner.ThrowIfAnyFailed();

            await QuiescePipelineAsync(state, output, cancellationToken);

            lock (state.Sync)
            {
                if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                    throw new OperationCanceledException("Run was cancelled.");
            }

            state.FinishedAt = DateTimeOffset.UtcNow;
            AutomationRunMetricsDocument? metricsSnapshot = null;
            if (MetricsCapturePolicy.ShouldCapture(state.Options.IsMetricsRun, validatorsPassed: true))
            {
                lock (state.Sync)
                {
                    if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                        throw new OperationCanceledException("Run was cancelled.");
                    state.Status = AutomationRunStatus.CollectingMetrics;
                }
                await _orchestrator.CompleteRunAsync(state.RunId);
                await callbacks.BroadcastStatus();
                output.WriteLine("Collecting step timings… this can take about a minute.");
                metricsSnapshot = await CaptureMetricsSnapshotAsync(
                    state, validatorResults, generationManifest, generationDurationMs, cancellationToken);
                lock (state.Sync)
                {
                    if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                        throw new OperationCanceledException("Run was cancelled.");
                }
            }
            else
            {
                await _orchestrator.CompleteRunAsync(state.RunId);
            }

            if (state.Options.FailRunOnBenchmark
                && metricsSnapshot?.Benchmark.Pass == false)
            {
                lock (state.Sync)
                {
                    if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                        throw new OperationCanceledException("Run was cancelled.");
                    state.Status = AutomationRunStatus.Failed;
                    state.Error = "Missed the time budget or saved limits: " + string.Join("; ", metricsSnapshot.Benchmark.Violations);
                    if (!cleanupAttempted)
                        state.RetentionNotice = RunCleanupGate.DataKeptNotice(state.Options.CleanupFhirData, state.Options.CleanupServiceData);
                }
                metricsSnapshot.Outcome = state.Status.ToString();
                var store = _hostServices.GetService<IRunMetricsStore>();
                if (store != null)
                    await store.UpsertAsync(metricsSnapshot, cancellationToken);
                await callbacks.BroadcastStatus();
                output.WriteLine($"Run failed: {state.Error}");
                if (!string.IsNullOrWhiteSpace(state.RetentionNotice))
                    output.WriteLine(state.RetentionNotice);
                return;
            }

            lock (state.Sync)
            {
                if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                    throw new OperationCanceledException("Run was cancelled.");
            }

            // Save the report manifest by report id before cleanup removes the service data it reads.
            await SaveReportManifestAsync(state, facilityId, state.ReportId ?? reportId, output, cancellationToken);

            var ownsFacility = FacilityClassification.RunOwns(
                state.RunId, facilityId, state.AutomationCreatedFacility, facilityId);
            removedFhir = RunCleanupGate.ShouldCleanup(scenarioConfig.CleanupFhirData, succeeded: true);
            removedService = RunCleanupGate.ShouldDeleteServiceData(
                scenarioConfig.CleanupServiceData, succeeded: true, ownsFacility);
            serviceKeptUnowned = scenarioConfig.CleanupServiceData && !ownsFacility;
            successDrain = await DrainLiveProvisioningAsync(state.RunId, state.RunCancellation.Token);
            lock (state.Sync)
            {
                if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                    throw new OperationCanceledException("Run was cancelled.");
            }

            if (successDrain == LiveProvisioningDrainResult.TimedOut)
            {
                lock (state.Sync)
                {
                    if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                        throw new OperationCanceledException("Run was cancelled.");
                    state.Status = AutomationRunStatus.Succeeded;
                    state.FinishedAt = DateTimeOffset.UtcNow;
                    // Do not claim the expunge already happened. The notice is replaced
                    // when the deferred cleanup actually finishes.
                    state.RetentionNotice = LiveProvisioningDrain.DeferredNotice;
                }

                await callbacks.BroadcastStatus();
                output.WriteLine("Run completed successfully.");
            }

            await provisioningScope.AfterSuccessDrainAsync(
                successDrain.Value,
                MarkSucceededAfterCleanupAsync,
                DeferredSuccessCleanupAsync,
                work => DeferRunScopeAsync(state.RunId, work),
                () => NoteLiveProvisioningDeferred(LiveProvisioningDrain.DeferredNotice));

            async Task MarkSucceededAfterCleanupAsync()
            {
                var retentionNotice = await RemoveSucceededRunDataAsync();
                lock (state.Sync)
                {
                    if (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
                        throw new OperationCanceledException("Run was cancelled.");
                    state.Status = AutomationRunStatus.Succeeded;
                    state.FinishedAt = DateTimeOffset.UtcNow;
                    state.RetentionNotice = retentionNotice;
                }

                await callbacks.BroadcastStatus();
                output.WriteLine("Run completed successfully.");
                if (!string.IsNullOrWhiteSpace(retentionNotice))
                    output.WriteLine(retentionNotice);
            }

            async Task DeferredSuccessCleanupAsync()
            {
                try
                {
                    var retentionNotice = await RemoveSucceededRunDataAsync();
                    lock (state.Sync)
                        state.RetentionNotice = retentionNotice;
                    if (!string.IsNullOrWhiteSpace(retentionNotice))
                        output.WriteLine(retentionNotice);
                    await callbacks.BroadcastStatus();
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Deferred cleanup failed for run {RunId}.", state.RunId);
                    output.WriteLine(
                        "WARNING: Cleanup did not finish after live provisioning stopped: " + ex.Message);
                    lock (state.Sync)
                        state.RetentionNotice = "Cleanup did not finish after live provisioning stopped.";
                    try
                    {
                        await callbacks.BroadcastStatus();
                    }
                    catch (Exception broadcastEx)
                    {
                        _logger.LogWarning(
                            broadcastEx,
                            "Could not publish the deferred cleanup failure for run {RunId}.",
                            state.RunId);
                    }
                }
                finally
                {
                    await ReleaseOwnedRunScopeAsync();
                }
            }

            async Task<string?> RemoveSucceededRunDataAsync()
            {
                var mappingsKeptForOtherRun = false;
                var reservation = _sharedEhrWork.ReserveCleanup(
                    state.RunId,
                    removedFhir ? fhirDataLoader.CreatedResourcePaths : [],
                    facilityId,
                    cleaningPaths: removedFhir,
                    cleaningFacility: removedService);
                if (removedFhir)
                {
                    var safe = new HashSet<string>(reservation.SafePaths, StringComparer.Ordinal);
                    var created = fhirDataLoader.CreatedResourcePaths.ToArray();
                    var heldBack = created.Where(path => !safe.Contains(path)).ToArray();
                    if (heldBack.Length > 0)
                        _sharedEhrWork.DeferExpunge(state.RunId, heldBack);
                    var forgotten = fhirDataLoader.ForgetCreatedResources(heldBack);
                    if (forgotten > 0)
                    {
                        output.WriteLine(
                            $"Kept {forgotten} FHIR resource(s) that another run on this EHR is still using.");
                    }

                    var due = _sharedEhrWork.TakeDeferredExpunge(state.RunId);
                    await ExpungeDeferredPathsAsync(due, CancellationToken.None);
                }

                if (removedService && reservation.FacilityHeldByAnotherRun)
                {
                    removedService = false;
                    mappingsKeptForOtherRun = true;
                    output.WriteLine("Kept service data and mappings because another run is still using this facility.");
                }

                cleanupAttempted = true;
                if (removedFhir || removedService)
                {
                    await RunCleanupHelper.CleanupAfterRunAsync(
                        new TestScenarioConfig
                        {
                            CleanupServiceData = removedService,
                            CleanupFhirData = removedFhir
                        },
                        services.GetRequiredService<IFacilityServiceClient>(),
                        services.GetRequiredService<INormalizationServiceClient>(),
                        services.GetRequiredService<IDataAcquisitionServiceClient>(),
                        services.GetRequiredService<IQueryDispatchServiceClient>(),
                        services.GetRequiredService<IReportServiceClient>(),
                        fhirDataLoader,
                        output,
                        facilityId,
                        reportId,
                        runSucceeded: true,
                        services.GetRequiredService<ICensusServiceClient>(),
                        cancellationToken);
                }

                var retentionNotice = RunCleanupGate.SuccessNotice(removedFhir, removedService, serviceKeptUnowned);
                if (mappingsKeptForOtherRun)
                {
                    const string kept = "Service data and mappings were kept because another run is still using this facility.";
                    retentionNotice = string.IsNullOrWhiteSpace(retentionNotice) ? kept : retentionNotice + " " + kept;
                }

                return retentionNotice;
            }
        }
        catch (OperationCanceledException) when (state.CancelRequested || state.Status == AutomationRunStatus.Cancelled)
        {
            _logger.LogInformation("Run {RunId} cancellation acknowledged.", state.RunId);
            lock (state.Sync)
            {
                if (!cleanupAttempted)
                {
                    state.RetentionNotice ??= RunCleanupGate.DataKeptNotice(
                        state.Options.CleanupFhirData, state.Options.CleanupServiceData);
                }
                else
                {
                    state.RetentionNotice ??= RunCleanupGate.SuccessNotice(removedFhir, removedService, serviceKeptUnowned);
                }
            }

            if (!string.IsNullOrWhiteSpace(state.RetentionNotice))
                output.WriteLine(state.RetentionNotice);
            await callbacks.BroadcastStatus();
        }
        catch (Exception ex)
        {
            var operationFailures = OperationFailedException.Collect(ex);
            bool cancelledAfterFault;
            var handedOff = provisioningScope.IsClosed;
            lock (state.Sync)
            {
                cancelledAfterFault = state.CancelRequested || state.Status == AutomationRunStatus.Cancelled;
                if (!cancelledAfterFault && !handedOff)
                {
                    state.Status = AutomationRunStatus.Failed;
                    state.Error = operationFailures.Count > 0
                        ? operationFailures[0].OneLineSummary
                        : ex.Message;
                    state.FinishedAt = DateTimeOffset.UtcNow;
                    // The timeout path sets this before the handoff. A throw before
                    // the scope closes must not claim cleanup will still run.
                    if (state.RetentionNotice == LiveProvisioningDrain.DeferredNotice)
                        state.RetentionNotice = null;
                }

                if (!cleanupAttempted && !handedOff)
                {
                    state.RetentionNotice ??= RunCleanupGate.DataKeptNotice(
                        state.Options.CleanupFhirData, state.Options.CleanupServiceData);
                }
            }

            if (handedOff && !cancelledAfterFault)
            {
                // Status is already Succeeded. The in-flight call owns cleanup and release.
                _logger.LogWarning(
                    ex,
                    "Run {RunId} already handed cleanup to the in-flight provisioning call.",
                    state.RunId);
                return;
            }

            if (cancelledAfterFault)
            {
                _logger.LogInformation(ex, "Run {RunId} faulted after cancel request: {ExceptionType}", state.RunId, ex.GetType().Name);
                if (!string.IsNullOrWhiteSpace(state.RetentionNotice))
                    output.WriteLine(state.RetentionNotice);
                await callbacks.BroadcastStatus();
                return;
            }

            // The upload path already wrote one warning and the failure block.
            if (operationFailures.Count == 0)
            {
                _logger.LogError(ex, "Run {RunId} failed", state.RunId);
                output.WriteLine($"Run failed: {ex.Message}");
            }

            await _orchestrator.CompleteRunAsync(state.RunId);
            await callbacks.BroadcastStatus();
            if (!string.IsNullOrWhiteSpace(state.RetentionNotice))
                output.WriteLine(state.RetentionNotice);
            await QuiescePipelineAsync(state, output, CancellationToken.None);
        }
        finally
        {
            await provisioningScope.FinishAsync(
                () => DrainLiveProvisioningAsync(state.RunId, state.RunCancellation.Token),
                ReleaseOwnedRunScopeAsync,
                async () =>
                {
                    try
                    {
                        await ReleaseOwnedRunScopeAsync();
                    }
                    catch (Exception ex)
                    {
                        // The provisioning call is unwinding. A release failure stays here.
                        _logger.LogWarning(ex, "Deferred release failed for run {RunId}.", state.RunId);
                    }
                },
                work => DeferRunScopeAsync(state.RunId, work),
                () => NoteLiveProvisioningDeferred(LiveProvisioningDrain.DeferredReleaseNotice));
        }
    }

    private async Task<LiveProvisioningDrainResult> DrainLiveProvisioningAsync(Guid runId, CancellationToken cancellationToken)
    {
        // A test double may return a null task. Nothing is in flight in that case.
        var pending = _liveInjector.DrainProvisioningAsync(runId, cancellationToken);
        if (pending == null)
            return LiveProvisioningDrainResult.Completed;
        return await pending;
    }

    private async Task DeferRunScopeAsync(Guid runId, Func<Task> work)
    {
        // The callback runs on the provisioning request. Keep this run's scope
        // so cleanup uses the system token for the initiator, not that request's cookie.
        var scoped = BackgroundServiceCallScope.Preserve(work);
        // A test double may return a null task. Run the work here so it is not dropped.
        var pending = _liveInjector.DeferUntilProvisioningStopsAsync(runId, scoped);
        if (pending == null)
            await scoped();
        else
            await pending;
    }

    private async Task ValidateRequiredServicesAsync(
        IAutomationOutput output,
        CancellationToken cancellationToken)
    {
        using var healthClient = _hostServices
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient();

        healthClient.Timeout = TimeSpan.FromSeconds(5);

        var requiredStartupServices = GetRequiredStartupServices(
            _monitoredServiceHealthUrls);

        await ValidateRequiredServicesCoreAsync(
            requiredStartupServices,
            (url, ct) => CheckHealthAsync(healthClient, url, ct),
            output.WriteLine,
            cancellationToken);
    }

    internal static IReadOnlyList<(string Name, string Url)> GetRequiredStartupServices(
        IReadOnlyList<(string Name, string Url)> monitoredServices)
    {
        return monitoredServices
            .Where(service =>
                string.Equals(
                    service.Name,
                    "Terminology",
                    StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    internal static async Task ValidateRequiredServicesCoreAsync(
        IReadOnlyList<(string Name, string Url)> services,
        Func<string, CancellationToken, Task<bool?>> checkHealth,
        Action<string> writeLine,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (services.Count == 0)
        {
            writeLine(
                "[Service Health] No dependency health URLs configured; skipping pre-flight check.");
            return;
        }

        foreach (var (name, url) in services)
        {
            cancellationToken.ThrowIfCancellationRequested();

            writeLine(
                $"[Service Health] Checking {name} before starting automation...");

            var healthy = await checkHealth(url, cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            if (healthy != true)
            {
                throw new InvalidOperationException(
                    $"{name} service is unavailable during pre-flight health check. " +
                    "Automation run cannot proceed.");
            }

            writeLine($"[Service Health] {name} is healthy.");
        }
    }


    internal static async Task<bool?> CheckHealthAsync(
    HttpClient client,
    string healthUrl,
    CancellationToken cancellationToken)
    {
        try
        {
            using var response = await client.GetAsync(
                healthUrl,
                cancellationToken);

            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// The facility's mock entries for one period, as the run summary records them.
    /// </summary>
    private static async Task<IEnumerable<object>> ReadMockDmrpEntriesAsync(IMockDmrpServiceClient client,
                                                                          string facilityId,
                                                                          int month,
                                                                          int year,
                                                                          CancellationToken cancellationToken)
    {
        var page = await client.SearchEntriesAsync(facilityId: facilityId,
                                                   reportingMonth: month,
                                                   reportingYear: year,
                                                   pageSize: 100,
                                                   cancellationToken: cancellationToken);

        if (!page.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to read MockDmrpApi entries for '{facilityId}' for {month}/{year}. " +
                $"HTTP {page.StatusCode}. Response: {page.RawBody}");
        }

        return (page.Body?.Records ?? [])
            .Select(e => (object)new
            {
                e.Id,
                e.FacilityId,
                e.Component,
                e.Measure,
                e.ReportingMonth,
                e.ReportingYear,
                e.IsReporting
            })
            .ToList();
    }

    private static async Task DeleteMockDmrpEntriesAsync(IMockDmrpServiceClient client,
                                                         string nhsnOrganizationId,
                                                         CancellationToken cancellationToken)
    {
        var deleted = await client.DeleteEntriesForFacilityAsync(nhsnOrganizationId, cancellationToken);

        if (!deleted.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to clean up MockDmrpApi entries for NHSN organization " +
                $"'{nhsnOrganizationId}'. HTTP {deleted.StatusCode}. Response: {deleted.RawBody}");
        }
    }

    private async Task QuiescePipelineAsync(MutableRunState state, IAutomationOutput output, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(state.FacilityId))
            return;

        try
        {
            var leftoverCleanup = _hostServices.GetService<LeftoverRunCleanupService>();
            if (leftoverCleanup == null)
                return;

            output.WriteLine($"Aborting in-flight pipeline work for facility '{state.FacilityId}'.");
            await leftoverCleanup.QuiesceFacilityAsync(
                state.FacilityId,
                state.ReportId,
                cancellationToken,
                deactivateSchedules: false);
        }
        catch (Exception ex)
        {
            output.WriteLine($"Warning: pipeline quiesce failed: {ex.Message}");
            _logger.LogWarning(ex, "Pipeline quiesce failed for run {RunId} facility {FacilityId}.", state.RunId, state.FacilityId.SanitizeForLog());
        }
    }

    internal static string GetDmrpMeasureName(string measureId)
    {
        // Mock DMRP stores Measure as nvarchar(50). Keep normal IDs identical to Backend E2E,
        // and hash the full ID so longer IDs with the same prefix get distinct, stable names.
        const int maxLength = 50;
        const int hashLength = 16;
        if (measureId.Length <= maxLength)
            return measureId;

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(measureId)));
        return $"{measureId[..(maxLength - hashLength - 1)]}-{hash[..hashLength]}";
    }

    internal static IReadOnlyList<string> PatientShapeKeys(ResolvedRunOptions options) =>
        options.PatientCohorts.Select(c => string.Join(':',
            c.PatientConfigurationId?.ToString("N") ?? "",
            c.ScheduledInpatientPattern?.ToString() ?? "",
            c.Intent?.EncounterClass ?? "",
            c.Intent?.DurationMinutes?.ToString() ?? "",
            c.Intent?.IncludeHypoglycemicInsulin?.ToString() ?? "",
            c.Intent?.PrimaryConditionSnomed ?? "",
            c.PatientCount.ToString())).ToList();

    private async Task<AutomationRunMetricsDocument?> CaptureMetricsSnapshotAsync(
        MutableRunState state,
        IReadOnlyList<PipelineSummarySnapshotBuilder.ValidatorResultSnapshot> validatorResults,
        GenerationManifest? generationManifest,
        long generationDurationMs,
        CancellationToken cancellationToken)
    {
        if (!state.Options.IsMetricsRun)
            return null;

        try
        {
            var service = _hostServices.GetService<IRunMetricsSnapshotService>();
            if (service == null)
                return null;

            var manifest = generationManifest?.ToSnapshot();
            var patientCount = manifest?.PatientCount
                ?? state.Options.PatientProfiles.Count
                    + state.Options.ImportedPatientIds.Count
                    + state.Options.ImportedPatientBundles.Count;
            if (patientCount <= 0)
                patientCount = state.Options.PatientCount;

            var resourcesMin = state.Options.PatientCohorts.FirstOrDefault()?.ResourcesPerPatientMin ?? state.Options.ResourcesPerPatient;
            var resourcesMax = state.Options.PatientCohorts.FirstOrDefault()?.ResourcesPerPatientMax ?? state.Options.ResourcesPerPatient;

            DateTime? reportCreatedAt = null;
            DateTime? submittedAt = null;
            try
            {
                var schedule = await _snapshotStore.GetDomainAsync<PipelineDataReader.ReportScheduleInfo>(
                    state.RunId, "schedule", cancellationToken);
                reportCreatedAt = schedule?.Data?.CreateDate;
                submittedAt = schedule?.Data?.SubmitReportDateTime;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Could not read report schedule timestamps for metrics run {RunId}", state.RunId);
            }

            return await service.CaptureAsync(
                new RunMetricsCaptureInput(
                    state.RunId,
                    state.ScenarioId,
                    state.RunNameOverride ?? state.Scenario.ToString(),
                    state.Options.BenchmarkKey,
                    state.Options.IsMetricsRun,
                    AutomationRunStatus.Succeeded.ToString(),
                    AllocatedOrganizationId(state) ?? string.Empty,
                    state.ReportId ?? string.Empty,
                    state.StartedAt ?? state.CreatedAt,
                    state.FinishedAt ?? DateTimeOffset.UtcNow,
                    state.Options.Seed,
                    patientCount,
                    resourcesMin,
                    resourcesMax,
                    manifest?.TotalResourceCount ?? 0,
                    validatorResults,
                    state.Options.TargetDurationSeconds,
                    state.Options.Concurrency,
                    state.Options.SelectedMeasures.Select(m => m.ToString()).ToList(),
                    state.Options.QueryPlanTemplateId,
                    state.Options.NormalizationSuiteId,
                    generationDurationMs,
                    reportCreatedAt,
                    submittedAt,
                    state.Options.SelectedMeasureIds.Select(id => id.ToString("N")).ToList(),
                    state.Options.MeasureBundleJsons,
                    PatientShapeKeys(state.Options)),
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist metrics snapshot for run {RunId}", state.RunId);
            return null;
        }
    }

    private static void MergeLiveManifestPatients(
        GenerationManifest? generationManifest,
        List<string> patientIds,
        TestScenarioConfig scenarioConfig)
    {
        if (generationManifest == null)
            return;

        foreach (var id in generationManifest.PatientIds)
        {
            if (string.IsNullOrWhiteSpace(id))
                continue;
            if (!patientIds.Contains(id, StringComparer.Ordinal))
                patientIds.Add(id);
            if (!scenarioConfig.PatientIds.Contains(id, StringComparer.Ordinal))
                scenarioConfig.PatientIds.Add(id);
        }
    }

    private static List<string> ComputeExpectedScheduledSubmittedPatientIds(
        IReadOnlyList<string> patientIds,
        IReadOnlyList<PatientProfile> profiles,
        IReadOnlyList<ProfiledMeasureType> selectedMeasures)
    {
        var expected = new List<string>();
        var count = Math.Min(patientIds.Count, profiles.Count);
        for (var i = 0; i < count; i++)
        {
            var profile = profiles[i];
            if (!profile.IsExpectedToBeSubmitted(selectedMeasures))
                continue;

            expected.Add(patientIds[i]);
        }

        return expected;
    }

    internal static FhirGenerationPipeline.AcquisitionSimulationConfig CreateAcquisitionSimulationConfig(
        QueryPlanInput effectiveQueryPlan,
        string clinicalPeriodStart,
        string clinicalPeriodEnd,
        OrganizationResourceMapTemplate? organizationResourceMapTemplate)
    {
        return new FhirGenerationPipeline.AcquisitionSimulationConfig
        {
            QueryPlan = effectiveQueryPlan,
            ClinicalPeriodStart = clinicalPeriodStart,
            ClinicalPeriodEnd = clinicalPeriodEnd,
            OrganizationLocationConditionFhirPaths = organizationResourceMapTemplate?.Conditions
                ?.Where(c => !string.IsNullOrWhiteSpace(c.FhirPath))
                .OrderBy(c => c.Priority)
                .Select(c => NormalizeOrgLocationFhirPathForDataAcquisition(c.FhirPath))
                .ToList(),
            // Keep simulation strict for date-filtered resources. Encounter-anchored
            // out-of-range override can over-predict scheduled ABS content for
            // Observation/DiagnosticReport/Procedure, causing false expected-key
            // assertions (e.g. Observation-001 / DxRpt-042 class mismatches).
            // We still allow encounter anchoring when a resource has no recognized
            // date shape (handled inside the simulator), but not when its recognized
            // date is outside the reporting window.
            AllowEncounterAnchoredDateOverrideForOutOfRange = false
        };
    }

    internal static GenerationPipelineRequest BuildProfileGenerationRequest(
        IReadOnlyList<ProfiledMeasureType> selectedMeasures,
        IReadOnlyList<PatientProfile> profiles,
        IReadOnlyList<ImportedPatientInput> importedPatients,
        IGeneratedPatientTemplateCache generatedTemplateCache)
    {
        return new GenerationPipelineRequest(
            SelectedMeasures: selectedMeasures,
            Profiles: profiles,
            ImportedPatients: importedPatients.Count > 0 ? importedPatients : null,
            GeneratedTemplateCache: generatedTemplateCache);
    }

    internal static GenerationPipelineRequest BuildNonProfileGenerationRequest(
        IReadOnlyList<ProfiledMeasureType> selectedMeasures,
        int patientCount,
        int resourcesPerPatient,
        int seed,
        IGeneratedPatientTemplateCache? generatedTemplateCache = null)
    {
        var syntheticCohorts = new List<PatientCohortDefinition>
        {
            PatientCohortDefinition.AllQualifying(
                selectedMeasures,
                patientCount: patientCount,
                resourcesMin: resourcesPerPatient,
                resourcesMax: resourcesPerPatient)
        };

        var syntheticProfiles = PatientCohortDefinition.ExpandProfiles(syntheticCohorts, seed);

        return new GenerationPipelineRequest(
            SelectedMeasures: selectedMeasures,
            Profiles: syntheticProfiles,
            ImportedPatients: null,
            GeneratedTemplateCache: generatedTemplateCache);
    }

    private async Task BindGeneratedTemplateCacheAsync(
        MutableRunState state,
        IReadOnlyList<string> generatedTemplateKeys,
        IAutomationOutput output)
    {
        var cacheBinding = await _generatedTemplateVersionStore.BindRunAsync(
            state.RunId,
            state.ScenarioId,
            state.RunNameOverride,
            generatedTemplateKeys,
            state.RunCancellation.Token);
        if (cacheBinding == null)
            return;

        lock (state.Sync)
        {
            state.GeneratedTemplateCacheVersionId = cacheBinding.VersionId;
            state.GeneratedTemplateCacheVersionNumber = cacheBinding.VersionNumber;
            state.GeneratedTemplateCacheScenarioKey = cacheBinding.ScenarioKey;
            state.GeneratedTemplateSetHash = cacheBinding.TemplateSetHash;
        }

        output.WriteLine($"[cache-version] Bound run to {cacheBinding.ScenarioKey} v{cacheBinding.VersionNumber} ({cacheBinding.VersionId}).");
    }

    private static IReadOnlyList<PatientProfile> AlignProfilesToPatientIds(
        IReadOnlyList<string> patientIds,
        IReadOnlyList<string> manifestPatientIds,
        IReadOnlyList<PatientProfile> manifestProfiles)
    {
        var map = new Dictionary<string, PatientProfile>(StringComparer.Ordinal);
        var count = Math.Min(manifestPatientIds.Count, manifestProfiles.Count);

        for (var i = 0; i < count; i++)
        {
            map[manifestPatientIds[i]] = manifestProfiles[i];
        }

        var aligned = new List<PatientProfile>(patientIds.Count);
        foreach (var patientId in patientIds)
        {
            if (!map.TryGetValue(patientId, out var profile))
                throw new InvalidOperationException($"Missing profile mapping for patient '{patientId}'.");

            aligned.Add(profile);
        }

        return aligned;
    }

    private static string ToZulu(DateTimeOffset value)
        => value.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ");

    /// <summary>
    /// Takes the facility gate, then drops a stale facility-wide abort.
    /// Success-path quiesce sets that flag while it still holds the gate, so the
    /// clear has to wait until this run is the one inside the gate.
    /// </summary>
    internal static async Task<IDisposable> AcquireFacilityAndClearStaleAbortAsync(
        string facilityId,
        IPipelineAbortRegistry? abortRegistry,
        IAutomationOutput output,
        Action<string> log,
        CancellationToken cancellationToken)
    {
        var gate = await FacilitySetupGate.AcquireAsync(facilityId, log, cancellationToken);
        try
        {
            await ClearStaleFacilityAbortAsync(abortRegistry, facilityId, output, cancellationToken);
            return gate;
        }
        catch
        {
            gate.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Clears a stale facility abort and then runs the scheduled workflow that
    /// produces ReportScheduled. The caller already holds <see cref="FacilitySetupGate"/>.
    /// </summary>
    internal static async Task<T> InvokeAfterClearingStaleFacilityAbortAsync<T>(
        IPipelineAbortRegistry? abortRegistry,
        string facilityId,
        IAutomationOutput output,
        Func<CancellationToken, Task<T>> next,
        CancellationToken cancellationToken)
    {
        await ClearStaleFacilityAbortAsync(abortRegistry, facilityId, output, cancellationToken);
        return await next(cancellationToken);
    }

    /// <summary>
    /// The id allocated at start. Empty when this state was built without one,
    /// which only happens outside <see cref="AutomationRunManager"/>.
    /// </summary>
    private static string? AllocatedOrganizationId(MutableRunState state)
    {
        if (!string.IsNullOrWhiteSpace(state.FacilityId))
            return state.FacilityId;
        if (!string.IsNullOrWhiteSpace(state.Options.NhsnOrganizationId))
            return state.Options.NhsnOrganizationId;
        return null;
    }

    private static string RequireOrganizationId(MutableRunState state)
    {
        var organizationId = AllocatedOrganizationId(state);
        if (!string.IsNullOrWhiteSpace(organizationId))
            return organizationId;

        throw new InvalidOperationException(
            "This run has no NHSN organization id. Start allocates one before execution.");
    }

    /// <summary>
    /// A previous run quiesces its facility id for the abort TTL. Clear that flag
    /// for this run's facility so Report does not drop the ReportScheduled event.
    /// Report-id flags are left in place.
    /// </summary>
    internal static async Task ClearStaleFacilityAbortAsync(
        IPipelineAbortRegistry? abortRegistry,
        string facilityId,
        IAutomationOutput output,
        CancellationToken cancellationToken)
    {
        if (abortRegistry == null
            || !await abortRegistry.IsAbortedAsync(facilityId, reportId: null, cancellationToken))
            return;

        await RunCleanupHelper.ClearFacilityAbortForNewRunAsync(abortRegistry, facilityId, cancellationToken);
        output.WriteLine(
            $"Cleared pipeline abort flag for facility '{facilityId}' so this run can schedule a report.");
    }

    private readonly record struct ScheduledReportWindow(DateTimeOffset Start, TimeSpan Duration);
    private readonly record struct ScheduledWorkflowState(string ReportTrackingId, Frequency Frequency);

    private static ScheduledReportWindow DeriveScheduledReportWindow(TestScenarioConfig scenarioConfig)
    {
        // scenarioConfig.StartDate/EndDate have already been set by RunExecutor early-phase.
        // Parse them back and derive the duration for the scheduled workflow.
        var start = DateTimeOffset.Parse(scenarioConfig.StartDate);
        var end = DateTimeOffset.Parse(scenarioConfig.EndDate);
        var duration = end - start;
        return new ScheduledReportWindow(start, duration);
    }

    private static async Task<ScheduledWorkflowState> ExecuteScheduledReportWorkflowAsync(
        ReportApiHelper reportHelper,
        IAutomationOutput output,
        string facilityId,
        IReadOnlyList<string> measureIds,
        IReadOnlyList<ProfiledMeasureType> selectedMeasures,
        TestScenarioConfig scenarioConfig,
        IReadOnlyList<string> patientIds,
        IReadOnlyList<PatientProfile> profiles,
        IPipelineAbortRegistry? abortRegistry,
        CancellationToken cancellationToken)
    {
        var scheduled = await StartAndReconcileScheduledReportAsync(
            reportHelper,
            output,
            facilityId,
            measureIds,
            selectedMeasures,
            scenarioConfig,
            abortRegistry,
            cancellationToken);

        var reportTrackingId = scheduled.ReportTrackingId;

        // Resolve each patient's census behavior from its scheduled inpatient pattern.
        // ScheduledInpatientPattern.GetCensusBehavior() is the single source of truth shared
        // with validation, so orchestration and expected-submission logic can never drift.
        //   - admitDuringWindow:     every patient that participates in the report period.
        //   - remainInpatient:       admitted and never discharged (captured by the
        //                            End-of-Report-Period job at the window boundary).
        //   - dischargeDuringWindow: admitted then discharged inside the window, which drives
        //                            a QueryDispatch discharge dispatch (data acquisition).
        var admitDuringWindow = new List<string>();
        var remainInpatient = new List<string>();
        var dischargeDuringWindow = new List<string>();

        if (profiles.Count < patientIds.Count)
        {
            output.WriteLine(
                $"[WARN] Scheduled workflow profile count ({profiles.Count}) is smaller than patient id count ({patientIds.Count}). " +
                "Missing profiles will use default scheduled inpatient behavior.");
        }

        for (var i = 0; i < patientIds.Count; i++)
        {
            var profile = i < profiles.Count ? profiles[i] : null;
            var participatesInScheduledFlow = profile?.IsExpectedToBeSubmitted(selectedMeasures) ?? true;

            if (!participatesInScheduledFlow)
                continue;

            var pattern = profile?.ScheduledInpatientPattern
                ?? DefaultScheduledInpatientPattern;
            var behavior = pattern.GetCensusBehavior();

            // Patterns whose entire stay sits outside the report period emit no census events;
            // their synthetic encounter dates keep them out of the report via measure-eval.
            if (!behavior.EmitAdmitDuringWindow)
                continue;

            admitDuringWindow.Add(patientIds[i]);
            if (behavior.EmitDischargeDuringWindow)
                dischargeDuringWindow.Add(patientIds[i]);
            else
                remainInpatient.Add(patientIds[i]);
        }

        output.WriteLine(
            $"Scheduled inpatient patterns resolved: admit-in-period={admitDuringWindow.Count}, " +
            $"remain-inpatient={remainInpatient.Count}, discharge-in-period={dischargeDuringWindow.Count}.");

        // --- Census snapshot 1: admit every in-period patient. ---
        // Each admit produces a PatientEvent that the Report service turns into a
        // PatientIdentified report entry, and Census records the encounter as admitted.
        if (admitDuringWindow.Count > 0)
        {
            output.WriteLine($"Census snapshot 1 — admitting {admitDuringWindow.Count} in-period patient(s)...");
            await reportHelper.PublishPatientListAcquiredAsync(
                facilityId,
                reportTrackingId,
                admitPatientIds: admitDuringWindow,
                dischargePatientIds: null);
        }

        // --- Census snapshot 2: keep remainers admitted, discharge the rest. ---
        if (dischargeDuringWindow.Count > 0)
        {
            // Let the admit events propagate (Census → PatientEvent → Report entry creation) so
            // every patient we are about to discharge already has an encounter and report entry.
            await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken);

            // The snapshot lists the still-admitted patients plus explicit discharges; Census
            // discharges the listed patients inside the window, which triggers the QueryDispatch
            // discharge dispatch (and therefore data acquisition) for those patients. Listing the
            // remain-inpatient patients keeps them out of Census's auto-discharge-by-omission.
            output.WriteLine($"Census snapshot 2 — discharging {dischargeDuringWindow.Count} in-period patient(s), keeping {remainInpatient.Count} inpatient...");
            await reportHelper.PublishPatientListAcquiredAsync(
                facilityId,
                reportTrackingId,
                admitPatientIds: remainInpatient,
                dischargePatientIds: dischargeDuringWindow);
        }

        // Remain-inpatient patients are intentionally left admitted; the End-of-Report-Period
        // job acquires them when the window closes.
        if (remainInpatient.Count > 0)
            output.WriteLine($"{remainInpatient.Count} patient(s) remain inpatient; they will be acquired by the end-of-report-period job.");

        return new ScheduledWorkflowState(reportTrackingId, scheduled.Frequency);
    }

    private static async Task<ScheduledWorkflowState> StartAndReconcileScheduledReportAsync(
        ReportApiHelper reportHelper,
        IAutomationOutput output,
        string facilityId,
        IReadOnlyList<string> measureIds,
        IReadOnlyList<ProfiledMeasureType> selectedMeasures,
        TestScenarioConfig scenarioConfig,
        IPipelineAbortRegistry? abortRegistry,
        CancellationToken cancellationToken)
    {
        var window = DeriveScheduledReportWindow(scenarioConfig);
        var scheduleFrequency = selectedMeasures.Contains(ProfiledMeasureType.NhsnAcuteCareHospitalMonthlyInitialPopulation)
            ? Frequency.Monthly
            : Frequency.Daily;

        var reportTrackingId = await reportHelper.StartScheduledReportAsync(
            facilityId,
            measureIds,
            window.Start,
            window.Duration,
            scheduleFrequency,
            reportTrackingId: Guid.NewGuid().ToString(),
            isMetricsRun: scenarioConfig.IsMetricsRun);

        // The ReportScheduled event is processed asynchronously, so the schedule record is not
        // committed the instant StartScheduledReportAsync returns. Block until Report has persisted
        // it: otherwise census PatientEvents can reach Report before the schedule exists.
        var persistedSchedule = await reportHelper.WaitForScheduledReportAsync(
            reportTrackingId,
            cancellationToken: cancellationToken,
            facilityId: facilityId,
            abortRegistry: abortRegistry);

        var persistedStartUtc = DateTime.SpecifyKind(persistedSchedule.ReportStartDate, DateTimeKind.Utc);
        var persistedEndUtc = DateTime.SpecifyKind(persistedSchedule.ReportEndDate, DateTimeKind.Utc);
        scenarioConfig.StartDate = ToZulu(new DateTimeOffset(persistedStartUtc));
        scenarioConfig.EndDate = ToZulu(new DateTimeOffset(persistedEndUtc));

        return new ScheduledWorkflowState(reportTrackingId, persistedSchedule.Frequency);
    }

    private async Task<ScheduledWorkflowState> ExecuteLiveScheduledReportWorkflowAsync(
        MutableRunState state,
        ExecutorCallbacks callbacks,
        ReportApiHelper reportHelper,
        IAutomationOutput output,
        string facilityId,
        IReadOnlyList<string> measureIds,
        TestScenarioConfig scenarioConfig,
        IReadOnlyList<string> patientIds,
        IReadOnlyList<string> isolatedImportedPatientIds,
        IReadOnlyList<PatientProfile>? profiles,
        GenerationManifest? generationManifest,
        FhirDataLoader fhirDataLoader,
        FhirGenerationConfig? generationConfig,
        GenerationRequirementsPlan? generationRequirementsPlan,
        FhirGenerationPipeline.AcquisitionSimulationConfig? acquisitionSimulation,
        IPipelineAbortRegistry? abortRegistry,
        CancellationToken cancellationToken)
    {
        var scheduled = await StartAndReconcileScheduledReportAsync(
            reportHelper,
            output,
            facilityId,
            measureIds,
            state.Options.SelectedMeasures,
            scenarioConfig,
            abortRegistry,
            cancellationToken);
        var reportTrackingId = scheduled.ReportTrackingId;

        var minutes = StartScenarioRequestResolver.NormalizeReportingWindowMinutes(state.Options.ReportingWindowMinutes);
        var windowStart = DateTimeOffset.UtcNow;
        var windowEnd = windowStart.AddMinutes(minutes);
        var automaticDischargeAt = LiveExpectedStateTracker.ComputeAutomaticDischargeAtUtc(windowStart, windowEnd);
        lock (state.Sync)
        {
            state.ReportId = reportTrackingId;
            state.LiveWindowStartUtc = windowStart;
            state.LiveWindowEndUtc = windowEnd;
        }

        var expectedFromManifest = generationManifest?.ExpectedSubmittedPatientIds()
            .ToHashSet(StringComparer.Ordinal);
        var seeds = LivePatientPoolBuilder.Build(
            patientIds, profiles, isolatedImportedPatientIds, expectedFromManifest);
        var censusPublisher = new LiveCensusPublisher(reportHelper, facilityId, reportTrackingId, output);
        var liveShape = (profiles ?? []).FirstOrDefault(p => p.IsExpectedToBeSubmitted(state.Options.SelectedMeasures))
            ?? (profiles ?? []).FirstOrDefault();
        ILivePatientProvisioner? patientProvisioner = generationManifest == null
            ? null
            : new LivePatientProvisioner(
                state.RunId,
                output,
                fhirDataLoader,
                generationManifest,
                state.Options.SelectedMeasures,
                state.Options.ResourcesPerPatient,
                state.Options.Seed,
                generationConfig,
                generationRequirementsPlan,
                acquisitionSimulation,
                _snapshotStore,
                _generatedTemplateCache,
                liveShape,
                state.Options.MeasureBundleJsons,
                _orchestrator,
                imported =>
                {
                    var paths = ImportedResourceRunScope.Isolate(
                        imported,
                        ImportedResourceRunScope.RunTag(state.RunId),
                        fhirDataLoader.FhirServerBase.AbsoluteUri);
                    _sharedEhrWork.Claim(state.RunId, paths);
                },
                () => _sharedEhrWork.ReserveImportLoad(state.RunId));
        _liveInjector.OpenSession(
            state.RunId,
            windowStart,
            windowEnd,
            generatedPatientIds: patientIds,
            censusPublisher: censusPublisher,
            poolSeeds: seeds,
            patientProvisioner: patientProvisioner,
            runCancellation: state.RunCancellation.Token);

        output.WriteLine(
            $"Live pool: {seeds.Count} patient(s), {seeds.Count(s => s.Origin == LivePatientOrigin.Import)} imported, {seeds.Count(s => s.ExpectedInReport == true)} expected in report.");
        var autoAdmits = await _liveInjector.ApplyAutomaticAdmitsAsync(state.RunId, cancellationToken);

        state.Status = AutomationRunStatus.LiveWindowOpen;
        await callbacks.BroadcastStatus();
        output.WriteLine(
            $"Live window open until {windowEnd:u}. Auto-admitted {autoAdmits.Count} patient(s). Optional Admit/Discharge/Generate/Upload/Reference until the window closes. Auto-discharges at {automaticDischargeAt:u}.");

        var remainingToDischarge = automaticDischargeAt - DateTimeOffset.UtcNow;
        if (remainingToDischarge > TimeSpan.Zero)
            await Task.Delay(remainingToDischarge, cancellationToken);

        var autoDischarges = await _liveInjector.ApplyAutomaticDischargesAsync(state.RunId, cancellationToken);
        output.WriteLine($"Automatic pattern discharges applied: {autoDischarges.Count}.");

        var remaining = windowEnd - DateTimeOffset.UtcNow;
        if (remaining > TimeSpan.Zero)
            await Task.Delay(remaining, cancellationToken);

        await _liveInjector.NotifyWindowClosingAsync(state.RunId, windowEnd, cancellationToken);
        await _liveInjector.FreezeAsync(state.RunId, cancellationToken);

        var expected = _liveInjector.GetState(state.RunId).ExpectedPopulation.ToList();
        lock (state.Sync)
        {
            state.LiveExpectedPopulation = expected;
            state.Status = AutomationRunStatus.ReportFinalization;
        }

        await callbacks.BroadcastStatus();
        output.WriteLine(
            $"Live window closed. Report inclusion expected={expected.Count} (admitted and predictor-qualifying). Finalizing report.");

        return new ScheduledWorkflowState(reportTrackingId, scheduled.Frequency);
    }

    private sealed class LiveCensusPublisher(
        ReportApiHelper reportHelper,
        string facilityId,
        string reportTrackingId,
        IAutomationOutput output) : ILiveCensusPublisher
    {
        public async Task PublishAsync(PatientEventType eventType, string patientId, CancellationToken cancellationToken)
        {
            if (eventType is not (PatientEventType.Admit or PatientEventType.Discharge))
                return;

            output.WriteLine($"Live census {eventType} — {patientId}");
            await reportHelper.PublishPatientListAcquiredAsync(
                facilityId,
                reportTrackingId,
                admitPatientIds: eventType == PatientEventType.Admit ? [patientId] : null,
                dischargePatientIds: eventType == PatientEventType.Discharge ? [patientId] : null);
        }
    }

    private static async Task WriteOrganizationLocationMappingStatusAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        CancellationToken cancellationToken)
    {
        try
        {
            var configsResp = await dataAcqClient.GetOrganizationLocationConfigurationsAsync(facilityId, cancellationToken);
            if (!configsResp.IsSuccessStatusCode)
            {
                output.WriteLine($"Org-location mapping status: unable to read configurations (HTTP {configsResp.StatusCode}).");
                return;
            }

            var configs = configsResp.Body ?? [];
            var activeConfigs = configs.Count(c => c.IsActive);
            var activeConditions = configs.Where(c => c.IsActive).Sum(c => c.Conditions?.Count ?? 0);

            var mappingsResp = await dataAcqClient.GetOrganizationLocationMappingsAsync(facilityId, cancellationToken);
            var mappings = mappingsResp.IsSuccessStatusCode
                ? mappingsResp.Body ?? []
                : [];
            var activeMappings = mappings.Count(m => m.IsActive);
            var orgMappings = mappings.Count(m => m.IsActive && m.IsOrgLocation);

            var encounterMappingsResp = await dataAcqClient.GetEncounterMappingsAsync(facilityId, cancellationToken);
            var encounterMappings = encounterMappingsResp.IsSuccessStatusCode
                ? encounterMappingsResp.Body ?? []
                : [];
            var orgEncounterMappings = encounterMappings.Count(m => m.MappedToOrg);

            output.WriteLine(
                $"Org-location mapping status: activeConfigs={activeConfigs}, activeConditions={activeConditions}, activeMappings={activeMappings}, orgMappings={orgMappings}, encounterMappings={encounterMappings.Count}, orgEncounterMappings={orgEncounterMappings}");

            if (activeConfigs == 0 || activeConditions == 0)
                output.WriteLine("  WARNING: Org-location mapping is not effectively enabled (missing active config/conditions).");
        }
        catch (Exception ex)
        {
            output.WriteLine($"Org-location mapping status: failed to query mapping state ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    private static FhirGenerationConfig ResolveFhirGenerationConfig(AutomationConfig automationConfig)
    {
        var includeLowValueOptionalReferences = automationConfig.FhirGeneration?.IncludeLowValueOptionalReferences ?? true;
        var distribution = automationConfig.FhirGeneration?.ResourceDistribution;
        if (distribution == null || distribution.Count == 0)
            return new FhirGenerationConfig
            {
                IncludeLowValueOptionalReferences = includeLowValueOptionalReferences
            };

        return new FhirGenerationConfig
        {
            IncludeLowValueOptionalReferences = includeLowValueOptionalReferences,
            ResourceDistribution = new Dictionary<string, double>(distribution, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static async Task EnsureOrganizationLocationConfigurationFromTemplateAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        OrganizationResourceMapTemplate? template,
        CancellationToken cancellationToken)
    {
        if (template == null)
        {
            await ClearOrganizationLocationConfigurationsAsync(dataAcqClient, output, facilityId, cancellationToken);
            return;
        }

        var conditions = template.Conditions
            .Where(c => !string.IsNullOrWhiteSpace(c.FhirPath))
            .OrderBy(c => c.Priority)
            .Select(c => new CreateOrganizationLocationConditionApiModel
            {
                FhirPath = NormalizeOrgLocationFhirPathForDataAcquisition(c.FhirPath),
                Priority = c.Priority
            })
            .ToList();

        if (conditions.Count == 0)
            throw new InvalidOperationException($"Organization resource map template '{template.Name}' has no valid conditions.");

        var existing = await ReadOrganizationLocationConfigurationsAsync(dataAcqClient, facilityId, cancellationToken);
        if (existing.Count > 0)
        {
            var normalizedTemplate = string.Join("\n", conditions.Select(c => $"{c.Priority}:{c.FhirPath}"));
            var hasMatchingActive = existing.Any(cfg =>
                cfg.IsActive
                && string.Join("\n", cfg.Conditions.OrderBy(c => c.Priority).Select(c => $"{c.Priority}:{c.FhirPath}")) == normalizedTemplate);

            if (hasMatchingActive)
            {
                output.WriteLine($"Org-location configuration for facility '{facilityId}' already matches template '{template.Name}'. Skipping create.");
                return;
            }

            await ClearOrganizationLocationConfigurationsAsync(dataAcqClient, output, facilityId, cancellationToken);
        }

        var create = await dataAcqClient.CreateOrganizationLocationConfigurationAsync(
            facilityId,
            new CreateOrganizationLocationConfigurationApiModel
            {
                Description = template.Description ?? $"Automation org-location mapping from template '{template.Name}'",
                IsActive = true,
                Conditions = conditions
            },
            cancellationToken);

        if (!create.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Failed to create organization location configuration for facility '{facilityId}' from template '{template.Name}'. HTTP {create.StatusCode}: {create.RawBody ?? "(no body)"}");

        output.WriteLine($"Ensured org-location configuration for facility '{facilityId}' from template '{template.Name}'.");
    }

    private static async Task ClearOrganizationLocationConfigurationsAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        IAutomationOutput output,
        string facilityId,
        CancellationToken cancellationToken)
    {
        var existing = await ReadOrganizationLocationConfigurationsAsync(dataAcqClient, facilityId, cancellationToken);
        if (existing.Count == 0)
        {
            output.WriteLine($"No organization location configuration to clear for facility '{facilityId}'.");
            return;
        }

        var deleted = await dataAcqClient.DeleteOrganizationLocationConfigurationsAsync(facilityId, cancellationToken);
        if (!deleted.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to clear organization location configuration for facility '{facilityId}'. HTTP {deleted.StatusCode}: {deleted.RawBody ?? "(no body)"}");
        }

        output.WriteLine($"Cleared {existing.Count} organization location configuration(s) for facility '{facilityId}'.");
    }

    /// <summary>
    /// A failed read is not an empty configuration. Treating it as empty leaves the previous
    /// mapping in place while the run applies a different template.
    /// </summary>
    private static async Task<List<OrganizationLocationConfigurationApiModel>> ReadOrganizationLocationConfigurationsAsync(
        IDataAcquisitionServiceClient dataAcqClient,
        string facilityId,
        CancellationToken cancellationToken)
    {
        var existing = await dataAcqClient.GetOrganizationLocationConfigurationsAsync(facilityId, cancellationToken);
        if (!existing.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Failed to read organization location configuration for facility '{facilityId}'. HTTP {existing.StatusCode}: {existing.RawBody ?? "(no body)"}");
        }

        return existing.Body ?? [];
    }

    private static string NormalizeOrgLocationFhirPathForDataAcquisition(string fhirPath)
    {
        var path = (fhirPath ?? string.Empty).Trim();
        if (path.StartsWith("Location.", StringComparison.OrdinalIgnoreCase))
            return path["Location.".Length..];

        return path;
    }

    /// <summary>
    /// Maps stored operator names to the Normalization API <c>ConditionOperator</c> numeric values.
    /// The API deserializes this as an enum and rejects the string "Equal".
    /// </summary>
    private static int ToConditionOperatorValue(string? operatorName)
    {
        if (int.TryParse(operatorName, out var numeric))
            return numeric;

        return operatorName?.Trim().ToLowerInvariant() switch
        {
            "equal" => 0,
            "greaterthan" => 1,
            "greaterthanorequal" => 2,
            "lessthan" => 3,
            "lessthanorequal" => 4,
            "notequal" => 5,
            "exists" => 6,
            "notexists" => 7,
            _ => 0
        };
    }

    private AutomationConfig ConfigFor(string? ehrSystemName)
    {
        var catalog = _hostServices.GetService<EhrSystemCatalog>();
        return catalog is null ? _automationConfig : catalog.Overlay(_automationConfig, ehrSystemName);
    }

    private ServiceProvider BuildRunServiceProvider(IAutomationOutput output, AutomationConfig runConfig)
    {
        var services = new ServiceCollection();

        services.AddSingleton(runConfig);
        services.AddSingleton(output);

        // Forward host-level configuration into the per-run container
        services.AddSingleton(_hostServices.GetRequiredService<IOptions<ServiceRegistry>>());
        services.AddSingleton(_hostServices.GetRequiredService<IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions>>());
        services.AddSingleton(_hostServices.GetRequiredService<IOptions<LinkTokenServiceSettings>>());
        services.AddSingleton(_hostServices.GetRequiredService<ICreateSystemToken>());

        var hostKafkaConnection = _hostServices.GetRequiredService<KafkaConnection>();
        services.AddSingleton(hostKafkaConnection);

        services.AddHttpClient();
        services.AddHttpClient<LokiScraper>((sp, client) =>
        {
            var cfg = sp.GetRequiredService<AutomationConfig>();
            if (!Uri.TryCreate(cfg.LokiBaseUrl, UriKind.Absolute, out var baseUri))
                throw new InvalidOperationException("Loki:Url must be an absolute URI.");

            client.BaseAddress = baseUri;
        });

        services.AddLinkSdk();

        services.AddSingleton(sp => {
                var cfg = sp.GetRequiredService<AutomationConfig>();
                return new FhirDataLoader(cfg.FhirServerBase, cfg.FhirServerOAuth, cfg.FhirServerBasicAuth);
            })
            .AddSingleton<PipelineDataReader>();

        services.AddTransient<ValidationApiHelper>();
        services.AddTransient<ReportApiHelper>();
        services.AddMockDmrpServiceClient(sp =>
        {
            var url = sp.GetRequiredService<IOptions<ServiceRegistry>>().Value.MockDmrpApiUrl;

            return string.IsNullOrWhiteSpace(url)
                ? throw new InvalidOperationException("ServiceRegistry:MockDmrpApiUrl is not configured.")
                : url;
        });
        services.AddTransient<ReportDatabaseValidator>();
        services.AddTransient<ReportAbsManifestValidator>();
        services.AddTransient<DataAcquisitionDatabaseValidator>();
        services.AddTransient<NormalizationDatabaseValidator>();
        services.AddTransient<HslocMappingRunValidator>();
        services.AddTransient<TenantDatabaseValidator>();
        services.AddTransient<ValidationResultsValidator>();
        services.AddTransient<VaasValidator>();
        services.AddTransient<PipelineSnapshot>();

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Parses a FHIR/scenario UTC timestamp. Returns null when the input is empty
    /// or unparseable. Used by the imported-patient warning when the imported
    /// encounter dates fall outside the configured report period.
    /// </summary>
    private static DateTime? TryParseUtc(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out var dto))
            return dto.UtcDateTime;
        return null;
    }

    private async Task TryPublishNormalizationEvidenceAsync(
        Guid runId,
        IAutomationOutput output,
        LokiScraper lokiScraper,
        string facilityId,
        string reportId,
        NormalizationSuiteResolution normalizationResolution,
        IReadOnlyList<NormalizationRuntimeSequenceStep> runtimeNormalizationSequences,
        GenerationManifest? generationManifest,
        DateTimeOffset startedAt,
        TimeSpan lookback,
        CancellationToken cancellationToken)
    {
        // One scrape, before the report download and the later validators, so the
        // run log and the details page can show execution evidence while the
        // authoritative suite validation still retries Loki on its own.
        try
        {
            var evidenceRequiredResourceTypes = EvidenceResourceTypes(normalizationResolution);
            var logs = await QueryNormalizationSummaryLinesAsync(
                lokiScraper,
                output,
                [facilityId, reportId],
                evidenceRequiredResourceTypes,
                startedAt,
                lookback,
                cancellationToken);
            output.WriteLine($"[Normalization Suite] Collected {logs.Count} normalization summary log line(s) before validation.");

            var evidence = NormalizationDiagnosticsWriter.Build(
                normalizationResolution,
                runtimeNormalizationSequences,
                logs);
            NormalizationEvidenceRunContext.Apply(
                evidence,
                generationManifest,
                generationManifest?.NormalizationSuiteAppliedToGenerator == true);
            NormalizationDiagnosticsWriter.WriteInventory(output, evidence);
            await _orchestrator.WriteDomainAsync(
                runId,
                NormalizationEvidenceSnapshot.Domain,
                RunHistorySlim.SlimNormalizationEvidence(evidence),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            output.WriteLine($"[Normalization Suite] Evidence collection before validation failed: {ex.Message}. Suite validation will query again.");
        }
    }

    private static List<string> EvidenceResourceTypes(NormalizationSuiteResolution resolution)
        => resolution.Sequences
            .SelectMany(s => s.Operations)
            .SelectMany(s => s.Operation.ResourceTypes)
            .Concat(resolution.StandaloneOperations.SelectMany(o => o.ResourceTypes))
            .Where(rt => !string.IsNullOrWhiteSpace(rt))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static async Task<List<string>> QueryNormalizationSummaryLinesAsync(
        LokiScraper lokiScraper,
        IAutomationOutput output,
        IReadOnlyList<string> runScopeFilters,
        IReadOnlyList<string> evidenceRequiredResourceTypes,
        DateTimeOffset startedAt,
        TimeSpan lookback,
        CancellationToken queryToken)
    {
        const string normalizationSummaryMarker = "[NormalizationExecutionSummary]";
        var logs = new List<string>();

        // Each Loki call stamps its own end time. Refresh coverage here so a
        // later resource type does not start after the run began.
        TimeSpan LookbackForThisRequest() =>
            LokiEvidenceQuery.LookbackForRequest(
                lookback,
                LokiEvidenceQuery.CoverageSince(startedAt, DateTimeOffset.UtcNow));

        Task<List<string>> QueryAsync(IReadOnlyList<string> filters, int limit, int maxPages) =>
            lokiScraper.QueryServiceLogsAsync(
                LokiScraper.Components.Normalization,
                normalizationSummaryMarker,
                LookbackForThisRequest(),
                additionalContainsFilters: filters,
                limit: limit,
                maxPages: maxPages,
                cancellationToken: queryToken);

        if (evidenceRequiredResourceTypes.Count > 0)
        {
            foreach (var resourceType in evidenceRequiredResourceTypes)
            {
                queryToken.ThrowIfCancellationRequested();
                var resourceTypeFilter = LokiEvidenceQuery.ResourceTypeContainsFilter(resourceType);
                var logsForResourceType = await QueryAsync([.. runScopeFilters, resourceTypeFilter], limit: 5000, maxPages: 20);

                if (logsForResourceType.Count == 0)
                {
                    queryToken.ThrowIfCancellationRequested();
                    output.WriteLine($"[Normalization Suite] Loki evidence for ResourceType={resourceType} returned no lines. Retrying with a smaller page size.");
                    logsForResourceType = await QueryAsync([.. runScopeFilters, resourceTypeFilter], limit: 500, maxPages: 40);
                }

                output.WriteLine($"[Normalization Suite] Loki evidence for ResourceType={resourceType}: {logsForResourceType.Count} line(s).");
                logs.AddRange(logsForResourceType);
            }

            if (logs.Count == 0)
            {
                output.WriteLine("[Normalization Suite] Per-type Loki filters returned 0 lines; retrying without ResourceType filter.");
                queryToken.ThrowIfCancellationRequested();
                logs = await QueryAsync(runScopeFilters, limit: 5000, maxPages: 20);
            }
        }
        else
        {
            queryToken.ThrowIfCancellationRequested();
            logs = await QueryAsync(runScopeFilters, limit: 5000, maxPages: 20);
        }

        return logs
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static void StampManifestNormalization(
        GenerationManifest manifest,
        NormalizationSuiteResolution resolution,
        OrganizationResourceMapTemplate? organizationResourceMapTemplate)
    {
        var suiteConfigured = resolution.SuiteId.HasValue
            && !string.Equals(resolution.SuiteName, "None", StringComparison.OrdinalIgnoreCase);
        manifest.AppliedNormalizationSuiteId = suiteConfigured ? resolution.SuiteId : null;
        manifest.AppliedNormalizationSuiteName = suiteConfigured ? resolution.SuiteName : null;
        manifest.NormalizationSuiteAppliedToGenerator = suiteConfigured;
        if (organizationResourceMapTemplate == null || organizationResourceMapTemplate.Id == Guid.Empty)
        {
            manifest.AppliedOrganizationResourceMapTemplateId = null;
            manifest.AppliedOrganizationResourceMapName = null;
            return;
        }

        manifest.AppliedOrganizationResourceMapTemplateId = organizationResourceMapTemplate.Id;
        manifest.AppliedOrganizationResourceMapName = string.IsNullOrWhiteSpace(organizationResourceMapTemplate.Name)
            ? null
            : organizationResourceMapTemplate.Name;
    }

    private static void WritePatientSourceLog(IAutomationOutput output, GenerationManifest manifest)
    {
        var origins = PatientOrigin.Resolve(
            manifest.PatientIds,
            manifest.PreExistingPatientIds,
            manifest.TemplateCacheKeyByPatient);
        var generated = origins.Values.Count(value => value == PatientOrigin.Generated);
        var uploaded = origins.Values.Count(value => value == PatientOrigin.Uploaded);
        var suiteName = string.IsNullOrWhiteSpace(manifest.AppliedNormalizationSuiteName)
            ? null
            : manifest.AppliedNormalizationSuiteName;

        if (generated > 0 && suiteName != null)
            output.WriteLine($"[Normalization Suite] FHIR generator produced {generated} patient(s) with normalization suite '{suiteName}'.");
        else if (generated > 0)
            output.WriteLine("[Normalization Suite] Generated patients were produced without a selected normalization suite.");

        if (uploaded > 0 && suiteName != null)
            output.WriteLine($"[Normalization Suite] {uploaded} uploaded patient(s) are associated with normalization suite '{suiteName}'.");
        else if (uploaded > 0)
            output.WriteLine($"[Normalization Suite] {uploaded} uploaded patient(s); no normalization suite is configured.");
    }

    private static PipelineSnapshot.NormalizationSuiteSnapshot BuildNormalizationSuiteSnapshot(NormalizationSuiteResolution resolution)
    {
        var sequences = resolution.Sequences
            .Select(s => new PipelineSnapshot.NormalizationSequenceSnapshot(
                s.SequenceName,
                s.Operations
                    .OrderBy(o => o.Sequence)
                    .Select(o => new PipelineSnapshot.NormalizationSequenceOperationSnapshot(
                        o.Sequence,
                        o.Operation.OperationType,
                        o.Operation.Name,
                        o.Operation.ResourceTypes))
                    .ToList()))
            .ToList();

        var standaloneOperations = resolution.StandaloneOperations
            .Select(o => new PipelineSnapshot.NormalizationSequenceOperationSnapshot(
                Sequence: 0,
                OperationType: o.OperationType,
                OperationName: o.Name,
                ResourceTypes: o.ResourceTypes))
            .ToList();

        return new PipelineSnapshot.NormalizationSuiteSnapshot(
            resolution.SuiteName,
            sequences,
            standaloneOperations);
    }

    private static GenerationRequirementsPlan BuildGenerationRequirementsPlan(
        NormalizationSuiteResolution resolution,
        OrganizationResourceMapTemplate? organizationResourceMapTemplate)
    {
        var plan = new GenerationRequirementsPlan
        {
            PlanName = resolution.SuiteName,
            Requirements = []
        };

        foreach (var op in resolution.Operations)
        {
            plan.Requirements.Add(new GenerationRequirement
            {
                Name = op.Name,
                RequirementType = op.OperationType,
                ResourceTypes = op.ResourceTypes.ToList(),
                SourceFhirPath = op.SourceFhirPath,
                CodeMapFhirPath = op.CodeMapFhirPath,
                ExtensionUrls = op.ExtensionUrls.ToList(),
                Conditions = op.Conditions.Select(c => new GenerationRequirementCondition
                {
                    FhirPathSource = c.FhirPathSource,
                    Operator = c.Operator,
                    Value = c.Value
                }).ToList(),
                CodeSystemMaps = op.CodeSystemMaps.Select(m => new GenerationRequirementCodeSystemMap
                {
                    SourceSystem = m.SourceSystem,
                    SourceCodes = m.CodeMaps.Keys.ToDictionary(k => k, _ => string.Empty, StringComparer.Ordinal)
                }).ToList()
            });
        }

        if (organizationResourceMapTemplate?.Conditions is { Count: > 0 })
        {
            foreach (var condition in organizationResourceMapTemplate.Conditions
                         .Where(c => !string.IsNullOrWhiteSpace(c.FhirPath))
                         .OrderBy(c => c.Priority))
            {
                plan.Requirements.Add(new GenerationRequirement
                {
                    Name = $"Organization Resource Map Condition {condition.Priority}",
                    RequirementType = "OrganizationLocationMapping",
                    ResourceTypes = ["Location"],
                    SourceFhirPath = condition.FhirPath.Trim()
                });
            }
        }

        return plan;
    }

    private static void ValidateDmrpScenario(ResolvedRunOptions options)
    {
        if (options.ReportMethod != ReportMethod.ScheduledReport)
        {
            throw new InvalidOperationException(
                "DMRP enrollment is currently supported only for scheduled report scenarios.");
        }

        if (options.SelectedMeasures.Count != 1 ||
            options.SelectedMeasures[0] !=
                ProfiledMeasureType.NhsnAcuteCareHospitalMonthlyInitialPopulation)
        {
            throw new InvalidOperationException(
                "DMRP enrollment is currently supported only for the ACH Monthly measure.");
        }
    }

    private static async Task ValidateDmrpConfigurationAsync(
        bool enableDmrp,
        IDmrpServiceClient dmrpClient,
        IAutomationOutput output)
    {
        var tenantDmrpEnabled = await IsTenantDmrpEnabledAsync(dmrpClient);

        if (enableDmrp && !tenantDmrpEnabled)
        {
            throw new InvalidOperationException(
                "DMRP is enabled for this Automation scenario, but DMRP is disabled in Tenant.");
        }

        output.WriteLine(
            $"DMRP configuration validated: scenario={(enableDmrp ? "enabled" : "disabled")}, " +
            $"Tenant={(tenantDmrpEnabled ? "enabled" : "disabled")}.");
    }

    private static async Task<bool> IsTenantDmrpEnabledAsync(
        IDmrpServiceClient dmrpClient)
    {
        var response = await dmrpClient.SearchFacilityReportingPlansAsync(pageSize: 1);

        // When Tenant DMRP is disabled, the DMRP routes are not registered.
        if ((int)response.StatusCode == StatusCodes.Status404NotFound)
            return false;

        // Anything other than success or the expected disabled-route 404 is a real
        // connectivity/auth/service problem and must not be treated as "disabled".
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Unable to determine Tenant DMRP configuration. " +
                $"DMRP reporting-plan probe returned HTTP {(int)response.StatusCode}.");
        }

        return true;
    }

    private sealed record NormalizationFacilitySetup(
        NormalizationSuiteResolution Resolution,
        List<NormalizationRuntimeSequenceStep> RuntimeSequences);

    /// <summary>
    /// Resolves the normalization suite and creates the appropriate operations and sequences
    /// via <see cref="FacilityConfigurationService"/>. Replaces the legacy
    /// <c>FacilityConfigurationService.EnsureNormalizationConfigAsync</c> which only created a single
    /// hard-coded CopyProperty operation.
    /// </summary>
    private async Task<NormalizationFacilitySetup> EnsureNormalizationFromSuiteAsync(
        INormalizationServiceClient normalizationClient,
        IAutomationOutput output,
        string facilityId,
        Guid? suiteId,
        CancellationToken cancellationToken,
        NormalizationSuiteResolution? preResolved = null,
        IReadOnlyList<string>? generatedPatientIds = null)
    {
        static string[] GetPlannedResourceTypes(NormalizationOperationDefinition planned)
            => planned.ResourceTypes
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                .ToArray();

        static bool TryTakeMatchingOperation(
            List<NormalizationOperationApiModel> candidates,
            string[] plannedResourceTypes,
            out NormalizationOperationApiModel? matched)
        {
            matched = candidates.FirstOrDefault(op =>
            {
                var returnedResourceTypes = op.OperationResourceTypes
                    .Select(ort => ort.Resource?.ResourceName)
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(r => r, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                return plannedResourceTypes.SequenceEqual(returnedResourceTypes, StringComparer.OrdinalIgnoreCase);
            }) ?? candidates.FirstOrDefault();

            if (matched == null)
                return false;

            candidates.Remove(matched);
            return true;
        }

        async Task<List<NormalizationOperationApiModel>> FetchAllFacilityOperationsAsync()
        {
            var all = new List<NormalizationOperationApiModel>();
            const int pageSize = 100;
            var pageNumber = 1;

            while (true)
            {
                var resp = await normalizationClient.SearchFacilityOperationsAsync(
                    facilityId,
                    pageSize: pageSize,
                    pageNumber: pageNumber,
                    cancellationToken: cancellationToken);

                if (!resp.IsSuccessStatusCode || resp.Body?.Records == null)
                    throw new InvalidOperationException($"Failed to search normalization operations for facility '{facilityId}' on page {pageNumber}. HTTP {(int)resp.StatusCode}");

                all.AddRange(resp.Body.Records);

                var totalPages = resp.Body.Metadata?.TotalPages ?? 1;
                if (pageNumber >= totalPages)
                    break;

                pageNumber++;
            }

            return all;
        }

        var resolution = preResolved ?? await _normalizationSuiteResolver.ResolveAsync(suiteId, cancellationToken);

        var existingOperations = await FetchAllFacilityOperationsAsync();
        if (existingOperations.Count > 0)
            output.WriteLine($"Normalization config for facility '{facilityId}' already has {existingOperations.Count} operation(s). Reconciling suite configuration idempotently.");

        output.WriteLine($"Using normalization suite: {resolution.SuiteName} ({resolution.Operations.Count} operation(s))");

        var runtimeSequences = new List<NormalizationRuntimeSequenceStep>();
        if (resolution.Operations.Count == 0)
        {
            if (existingOperations.Count > 0)
            {
                var deletedOps = await FacilityConfigurationService.DeleteNormalizationOperationsAsync(
                    normalizationClient, facilityId, cancellationToken);
                if (!deletedOps.Success && deletedOps.StatusCode != 404)
                {
                    throw new InvalidOperationException(
                        $"Failed to clear normalization operations for facility '{facilityId}'. HTTP {deletedOps.StatusCode}: {deletedOps.RawBody ?? "(no body)"}");
                }
            }

            // Deleting the operations already removes their sequences, so this delete is often a 404.
            // A facility can also have sequences and no operations. Either way, nothing left is success.
            var deletedSequences = await FacilityConfigurationService.DeleteNormalizationSequencesAsync(
                normalizationClient, facilityId, resourceType: null, cancellationToken);
            if (!deletedSequences.Success && deletedSequences.StatusCode != 404)
            {
                throw new InvalidOperationException(
                    $"Failed to clear normalization sequences for facility '{facilityId}'. HTTP {deletedSequences.StatusCode}: {deletedSequences.RawBody ?? "(no body)"}");
            }

            if (existingOperations.Count == 0 && deletedSequences.StatusCode == 404)
                output.WriteLine("Normalization suite has no operations — skipping normalization configuration.");
            else
                output.WriteLine($"Cleared normalization configuration for facility '{facilityId}' because the suite has none.");

            return new NormalizationFacilitySetup(resolution, runtimeSequences);
        }

        // Track sequence intent in suite order; operation IDs are resolved after reconciliation.
        var createdOpsByResourceType = new Dictionary<string, List<(Guid OpId, int Order, string Name, string Type)>>(StringComparer.OrdinalIgnoreCase);

        var existingPoolByKey = existingOperations
            .GroupBy(op => (op.Name ?? string.Empty, op.OperationType ?? string.Empty), EqualityComparer<(string Name, string Type)>.Default)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (var opDef in resolution.Operations)
        {
            var plannedResourceTypes = GetPlannedResourceTypes(opDef);
            var key = (opDef.Name ?? string.Empty, opDef.OperationType ?? string.Empty);
            if (existingPoolByKey.TryGetValue(key, out var existingCandidates)
                && TryTakeMatchingOperation(existingCandidates, plannedResourceTypes, out var existingMatch)
                && existingMatch != null)
            {
                output.WriteLine($"  Using existing operation: {opDef.Name} ({opDef.OperationType}) for [{string.Join(", ", plannedResourceTypes)}]");
                continue;
            }

            var apiOp = new CreateNormalizationOperationDetailsApiModel
            {
                OperationType = opDef.OperationType ?? string.Empty,
                Name = opDef.Name ?? string.Empty,
                Description = opDef.Description ?? string.Empty,
                SourceFhirPath = opDef.SourceFhirPath ?? string.Empty,
                TargetFhirPath = opDef.TargetFhirPath ?? string.Empty
            };

            // Populate type-specific fields.
            switch (opDef.OperationType)
            {
                case "ConditionalTransform":
                    apiOp.TargetFhirPath = opDef.ConditionTargetFhirPath ?? string.Empty;
                    apiOp.TargetValue = opDef.ConditionTargetValue;
                    apiOp.Conditions = opDef.Conditions.Select(c => new CreateNormalizationConditionApiModel
                    {
                        FhirPathSource = c.FhirPathSource,
                        Operator = ToConditionOperatorValue(c.Operator),
                        Value = c.Value
                    }).ToList();
                    break;
                case "CodeMap":
                case "HSLOCMap":
                    var codeMaps = string.Equals(opDef.OperationType, "HSLOCMap", StringComparison.OrdinalIgnoreCase)
                        ? HslocAutomationMaps.Merge(opDef.CodeSystemMaps, generatedPatientIds)
                        : opDef.CodeSystemMaps;
                    apiOp.FhirPath = string.IsNullOrWhiteSpace(opDef.CodeMapFhirPath)
                        ? (string.Equals(opDef.OperationType, "HSLOCMap", StringComparison.OrdinalIgnoreCase) ? "type" : opDef.CodeMapFhirPath)
                        : opDef.CodeMapFhirPath;
                    apiOp.CodeSystemMaps = codeMaps.Select(csm => new CreateNormalizationCodeSystemMapApiModel
                    {
                        SourceSystem = csm.SourceSystem,
                        TargetSystem = csm.TargetSystem,
                        CodeMaps = csm.CodeMaps.ToDictionary(
                            kvp => kvp.Key,
                            kvp => new CreateNormalizationCodeMapEntryApiModel { Code = kvp.Value.Code, Display = kvp.Value.Display })
                    }).ToList();
                    if (string.Equals(opDef.OperationType, "HSLOCMap", StringComparison.OrdinalIgnoreCase)
                        && (apiOp.CodeSystemMaps.Count == 0 || apiOp.CodeSystemMaps.All(m => m.CodeMaps.Count == 0)))
                    {
                        throw new InvalidOperationException(
                            $"HSLOCMap operation '{opDef.Name}' has no CodeSystemMaps. Mapping cannot run.");
                    }
                    break;
                case "RemoveExtensions":
                    apiOp.ExtensionUrls = [.. (opDef.ExtensionUrls ?? [])
                        .Select(u => u?.Trim() ?? "")
                        .Where(u => Uri.TryCreate(u, UriKind.Absolute, out _))];
                    if (apiOp.ExtensionUrls.Count == 0)
                    {
                        output.WriteLine($"  Skipping '{opDef.Name}' (RemoveExtensions): no absolute extension URLs remain after filtering.");
                        continue;
                    }
                    break;
                case "CopyLocationAliasToTypeIteratively":
                    apiOp.MaxIterations = opDef.MaxIterations;
                    apiOp.SplitOnComma = opDef.SplitOnComma;
                    break;
            }

            var createResp = await FacilityConfigurationService.CreateNormalizationOperationAsync(
                normalizationClient,
                new CreateNormalizationOperationRequestApiModel
                {
                    ResourceTypes = opDef.ResourceTypes,
                    FacilityId = facilityId,
                    Operation = apiOp,
                    Description = opDef.Description ?? string.Empty,
                    VendorVersionIds = []
                },
                cancellationToken);

            if (!createResp.Success)
            {
                var detail = string.IsNullOrWhiteSpace(createResp.RawBody) ? "" : $": {createResp.RawBody}";
                throw new InvalidOperationException($"Failed to create normalization operation '{opDef.Name}' ({opDef.OperationType}) for facility '{facilityId}'. HTTP {createResp.StatusCode}{detail}");
            }

            output.WriteLine($"  Created operation: {opDef.Name} ({opDef.OperationType}) for [{string.Join(", ", opDef.ResourceTypes)}]");

        }

        foreach (var leftover in existingPoolByKey.SelectMany(pair => pair.Value))
        {
            var deleted = await FacilityConfigurationService.DeleteNormalizationOperationAsync(
                normalizationClient, facilityId, leftover.Id, cancellationToken);
            if (!deleted.Success && deleted.StatusCode != 404)
            {
                throw new InvalidOperationException(
                    $"Failed to remove normalization operation '{leftover.Name}' ({leftover.OperationType}) for facility '{facilityId}'. HTTP {deleted.StatusCode}: {deleted.RawBody ?? "(no body)"}");
            }

            output.WriteLine($"  Removed operation that is not in suite '{resolution.SuiteName}': {leftover.Name} ({leftover.OperationType})");
        }

        // Create sequences per resource type.
        // We need to get operations back from the API since the create response may not give IDs directly.
        // Instead, re-search to find newly created ops and build sequences.
        var allReturnedOperations = await FetchAllFacilityOperationsAsync();

        if (allReturnedOperations.Count > 0)
        {
            var availableByKey = allReturnedOperations
                .GroupBy(op => (op.Name ?? string.Empty, op.OperationType ?? string.Empty),
                    EqualityComparer<(string Name, string Type)>.Default)
                .ToDictionary(g => g.Key, g => g.ToList());

            for (var i = 0; i < resolution.Operations.Count; i++)
            {
                var planned = resolution.Operations[i];
                var key = (planned.Name ?? string.Empty, planned.OperationType ?? string.Empty);
                if (!availableByKey.TryGetValue(key, out var candidates) || candidates.Count == 0)
                {
                    throw new InvalidOperationException($"Could not map normalization operation '{planned.Name}' ({planned.OperationType}) from API search results for facility '{facilityId}'.");
                }

                var plannedResourceTypes = GetPlannedResourceTypes(planned);
                if (!TryTakeMatchingOperation(candidates, plannedResourceTypes, out var matched) || matched == null)
                    throw new InvalidOperationException($"Could not map normalization operation '{planned.Name}' ({planned.OperationType}) from API search results for facility '{facilityId}'.");

                foreach (var resourceType in plannedResourceTypes)
                {
                    if (!createdOpsByResourceType.TryGetValue(resourceType, out var mapped))
                    {
                        mapped = [];
                        createdOpsByResourceType[resourceType] = mapped;
                    }

                    mapped.Add((matched.Id, i + 1, planned.Name ?? string.Empty, planned.OperationType ?? string.Empty));
                }
            }

            // Per-resource-type 1..N numbering must stay aligned with
            // NormalizationRuntimeSequencePlanner (suite sequences, then standalone).
            foreach (var (resourceType, ops) in createdOpsByResourceType)
            {
                var ordered = ops.OrderBy(o => o.Order).ToList();
                var sequences = ordered
                    .Select((o, idx) => new CreateNormalizationOperationSequenceApiModel
                    {
                        OperationId = o.OpId,
                        Sequence = idx + 1
                    })
                    .ToList();

                var seqResp = await FacilityConfigurationService.CreateNormalizationSequencesAsync(
                    normalizationClient, facilityId, resourceType, sequences, cancellationToken);
                if (seqResp.Success)
                {
                    output.WriteLine($"  Created operation sequence for resource type: {resourceType} ({sequences.Count} op(s))");
                    for (var idx = 0; idx < ordered.Count; idx++)
                    {
                        var step = new NormalizationRuntimeSequenceStep
                        {
                            ResourceType = resourceType,
                            Sequence = idx + 1,
                            OperationType = ordered[idx].Type,
                            OperationName = ordered[idx].Name
                        };
                        runtimeSequences.Add(step);
                        output.WriteLine($"    [runtime] {resourceType}#{step.Sequence} {step.OperationType} '{step.OperationName}'");
                    }
                }
                else
                    throw new InvalidOperationException($"Failed to create normalization sequence for resource type '{resourceType}' in facility '{facilityId}'. HTTP {seqResp.StatusCode}");
            }
        }

        return new NormalizationFacilitySetup(resolution, runtimeSequences);
    }
}

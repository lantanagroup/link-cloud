using Automation.UI.Services;
using Link.UI.Services.ReportBatches;
using Automation.UI.Services.ApiHealth;
using Automation.UI.Services.TestRail;
using Automation.UI.Services.ApiHealth.Seeding;
using Automation.UI.Services.ApiHealth.TestSuites;
using Automation.UI.Services.ConfigurationGeneration;
using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Models;
using LantanaGroup.Link.Normalization.Engine;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Driver;

namespace Link.UI.Services;

/// <summary>
/// Hosts the automation run engine in this process. Startup recovery is the
/// existing single-engine behavior. Do not run another engine against the same database.
/// </summary>
public sealed class LinkAutomationEngineStatus
{
    public bool Ready { get; init; }

    public string? Message { get; init; }

    public const string BlobMissingMessage =
        "Bundle storage is not configured. Set InternalBlobStorage:ConnectionString and InternalBlobStorage:BlobContainerName.";

    public const string KafkaMissingMessage =
        "Kafka is not configured. Set KafkaConnection:BootstrapServers before starting a run.";

    public const string LokiMissingMessage =
        "Loki is not configured. Set Loki:Url to an absolute http or https URI and set Loki:App.";

    public const string PipelineAbortMissingMessage =
        "Pipeline abort storage is not configured. Set ConnectionStrings:Redis, or PipelineAbort:AllowInMemory for this single process.";
}

public static class LinkAutomationEngine
{
    public static LinkAutomationEngineStatus Add(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AutomationConfig>(configuration.GetSection("Automation"));
        services.AddHttpClient(EhrSystemReadinessChecker.HttpClientName, client =>
        {
            client.Timeout = EhrSystemReadinessChecker.Timeout;
        });
        services.AddSingleton<EhrSystemCatalog>();
        services.AddSingleton<EhrSystemReadinessChecker>();

        var status = Register(services, configuration);
        services.AddSingleton(status);
        return status;
    }

    private static LinkAutomationEngineStatus Register(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration["MongoDB:ConnectionString"];
        var databaseName = configuration["MongoDB:DatabaseName"]?.Trim();
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(databaseName))
        {
            return NotReady(AutomationRunReader.NotConfiguredMessage);
        }

        if (string.IsNullOrWhiteSpace(configuration["InternalBlobStorage:ConnectionString"])
            || string.IsNullOrWhiteSpace(configuration["InternalBlobStorage:BlobContainerName"]))
        {
            return NotReady(LinkAutomationEngineStatus.BlobMissingMessage);
        }

        var kafka = configuration.GetSection(KafkaConstants.SectionName).Get<KafkaConnection>();
        if (kafka is null || kafka.BootstrapServers is null || kafka.BootstrapServers.Count == 0
            || kafka.BootstrapServers.All(string.IsNullOrWhiteSpace))
        {
            return NotReady(LinkAutomationEngineStatus.KafkaMissingMessage);
        }

        var lokiUrl = configuration["Loki:Url"]?.Trim();
        var lokiApp = configuration["Loki:App"]?.Trim();
        if (string.IsNullOrWhiteSpace(lokiApp)
            || !Uri.TryCreate(lokiUrl, UriKind.Absolute, out var lokiUri)
            || (lokiUri.Scheme != Uri.UriSchemeHttp && lokiUri.Scheme != Uri.UriSchemeHttps))
        {
            return NotReady(LinkAutomationEngineStatus.LokiMissingMessage);
        }

        // Named EHR entries are validated before the storage probe, so a bad entry is
        // reported even when storage is unreachable. A bad entry would otherwise throw
        // when the catalog or AutomationConfig is first resolved. Report it as not ready
        // instead, like the other automation configuration failures.
        var ehrProblem = NamedEhrConfigurationProblem(configuration);
        if (ehrProblem is not null)
            return NotReady(ehrProblem);

        connectionString = NormalizeLocalConnectionString(connectionString);
        MongoClientSettings probeSettings;
        try
        {
            probeSettings = MongoClientSettings.FromConnectionString(connectionString);
        }
        catch (Exception)
        {
            return NotReady(AutomationRunReader.SettingsRejectedMessage);
        }

        try
        {
            probeSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(3);
            probeSettings.ConnectTimeout = TimeSpan.FromSeconds(3);
            var probe = new MongoClient(probeSettings);
            probe.GetDatabase(databaseName).RunCommand<BsonDocument>(new BsonDocument("ping", 1));
        }
        catch (Exception)
        {
            return NotReady(AutomationRunReader.UnreachableMessage);
        }

        try
        {
            services.AddPipelineAbortRegistry(configuration);
        }
        catch (InvalidOperationException)
        {
            return NotReady(LinkAutomationEngineStatus.PipelineAbortMissingMessage);
        }

        services.Configure<AutomationConfig>(configuration.GetSection("Automation"));
        services.Configure<FacilityIdFormatSettings>(configuration.GetSection(FacilityIdFormatSettings.SectionName));
        services.PostConfigure<AutomationConfig>(cfg =>
        {
            cfg.LokiBaseUrl = lokiUrl!.TrimEnd('/');
            cfg.LokiAppLabel = lokiApp!;
            ApplyDefaultEhrSystem(configuration, cfg);
        });
        services.Configure<LeftoverRunCleanupOptions>(configuration.GetSection(LeftoverRunCleanupOptions.SectionName));
        services.Configure<ImportedBundleBlobStorageSettings>(configuration.GetSection(ImportedBundleBlobStorageSettings.Key));

        var runtimeSettings = MongoClientSettings.FromConnectionString(connectionString);
        services.AddSingleton<IMongoClient>(_ => new MongoClient(runtimeSettings));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(databaseName));
        services.AddSingleton(kafka);

        services.AddSingleton<MongoIndexManager>();
        services.AddSingleton<IImportedBundleContentStore, AzureBlobImportedBundleContentStore>();
        services.AddSingleton<ISnapshotPayloadStore, AzureBlobSnapshotPayloadStore>();
        services.AddSingleton<IGeneratedPatientTemplateCache, MongoGeneratedPatientTemplateCache>();
        services.AddSingleton<GeneratedTemplateCacheVersionStore>();
        services.AddSingleton<IGeneratedTemplateCacheVersionLookup>(sp => sp.GetRequiredService<GeneratedTemplateCacheVersionStore>());
        services.AddSingleton<GeneratedPatientBundleReplayService>();
        services.AddSingleton<ImportedBundleExecutionResolver>();
        services.AddSingleton<ISnapshotStore, MongoSnapshotStore>();
        services.AddSingleton<ICleanupSettingsStore, MongoCleanupSettingsStore>();
        services.AddSingleton<ICleanupReportStore, MongoCleanupReportStore>();
        services.AddSingleton<IScenarioStore, MongoScenarioStore>();
        services.AddSingleton<IQueryPlanTemplateStore, MongoQueryPlanTemplateStore>();
        services.AddSingleton<IMeasureTemplateStore, MongoMeasureTemplateStore>();
        services.AddSingleton<INormalizationStore, MongoNormalizationStore>();
        services.AddSingleton<IOrganizationResourceMapTemplateStore, MongoOrganizationResourceMapTemplateStore>();
        services.AddSingleton<IPatientConfigurationStore, MongoPatientConfigurationStore>();
        services.AddSingleton<IFacilityTemplateStore, MongoFacilityTemplateStore>();
        services.AddSingleton<IGenerationCatalogStore, MongoGenerationCatalogStore>();
        services.AddHttpClient("TerminologyLookup");
        services.AddSingleton<ITerminologyCodeLookup, TerminologyCodeLookup>();
        services.AddNormalizationEngine();
        services.AddSingleton<BundleConfigurationGenerationService>();

        services.AddScoped<LantanaGroup.Link.Automation.Link.Helpers.PipelineDataReader>();
        services.TryAddSingleton(TimeProvider.System);

        services.AddHostedService<PatientConfigurationSeedService>();
        services.AddHostedService<ScenarioSeedService>();
        services.AddHostedService<MeasureTemplateSeedService>();
        services.AddHostedService<QueryPlanTemplateSeedService>();
        services.AddHostedService<NormalizationSuiteSeedService>();
        services.AddHostedService<OrganizationResourceMapTemplateSeedService>();
        services.AddHostedService<FacilityTemplateSeedService>();
        services.AddHostedService<GenerationCatalogSeedService>();
        services.AddSingleton<IScenarioStartupRecoveryDeferral, ReportBatchStartupRecoveryDeferral>();
        services.AddHostedService<ScenarioRunStartupRecoveryService>();
        services.AddHostedService<PatientBundleExternalizationMigrationService>();

        services.AddSingleton<RunSnapshotOrchestrator>();
        services.AddHostedService(sp => sp.GetRequiredService<RunSnapshotOrchestrator>());
        services.AddSingleton<LeftoverRunCleanupService>();
        services.AddSingleton<ILeftoverRunCleanup>(sp => sp.GetRequiredService<LeftoverRunCleanupService>());
        services.AddHostedService(sp => sp.GetRequiredService<LeftoverRunCleanupService>());
        services.AddSingleton<ILivePatientEventInjector, LivePatientEventInjector>();
        services.AddSingleton<PatientReplacementManager>();
        services.AddSingleton<IAutomationRunManager, AutomationRunManager>();
        services.AddSingleton<IAutomationUiMetrics, AutomationUiServiceMetrics>();
        services.AddSingleton<IRunMetricsStore, MongoRunMetricsStore>();
        services.AddSingleton<IMetricsBenchmarkStore, MongoMetricsBenchmarkStore>();
        services.Configure<TelemetrySettings>(configuration.GetSection("Telemetry"));
        services.PostConfigure<TelemetrySettings>(settings =>
        {
            settings.PrometheusQueryEndpoint = PrometheusHistogramClient.ResolveQueryEndpoint(settings.PrometheusQueryEndpoint);
        });
        services.AddHttpClient<IPrometheusHistogramClient, PrometheusHistogramClient>((sp, client) =>
        {
            var endpoint = sp.GetRequiredService<IOptions<TelemetrySettings>>().Value.PrometheusQueryEndpoint;
            if (!string.IsNullOrWhiteSpace(endpoint))
                client.BaseAddress = new Uri(endpoint.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddTransient<ILiveProcessUtilizationService, LiveProcessUtilizationService>();
        services.AddTransient<IRunMetricsSnapshotService, RunMetricsSnapshotService>();
        services.AddSingleton<MetricsRunPresenter>();
        services.AddSingleton<IRunExportService, RunExportService>();

        services.AddSingleton<IApiHealthRunStore, MongoApiHealthRunStore>();
        services.AddSingleton<IServiceTestSuite, AdminBffTestSuite>();
        services.AddSingleton<IServiceTestSuite, AccountServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, AuditServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, CensusServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, DataAcquisitionTestSuite>();
        services.AddSingleton<IServiceTestSuite, DmrpTestSuite>();
        services.AddSingleton<IServiceTestSuite, MeasureEvalTestSuite>();
        services.AddSingleton<IServiceTestSuite, NormalizationTestSuite>();
        services.AddSingleton<IServiceTestSuite, QueryDispatchTestSuite>();
        services.AddSingleton<IServiceTestSuite, ReportServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, SubmissionServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, TenantServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, TerminologyServiceTestSuite>();
        services.AddSingleton<IServiceTestSuite, ValidationServiceTestSuite>();
        if (configuration.GetValue<bool>("ApiHealth:EnableAdminBffAuthSuite"))
            services.AddSingleton<IServiceTestSuite, AdminBffAuthTestSuite>();
        services.AddSingleton<ApiEndpointRegistry>();
        services.AddSingleton<ApiHealthExecutionRunManager>();
        services.AddSingleton<IApiHealthExecutionRunManager>(sp => sp.GetRequiredService<ApiHealthExecutionRunManager>());
        services.AddSingleton<IApiHealthSeedContextAccessor, ApiHealthSeedContextAccessor>();
        services.AddSingleton<IApiHealthSeedOrchestrator, ApiHealthSeedOrchestrator>();
        services.AddHostedService<ApiHealthStartupRecoveryService>();
        services.AddHttpClient("ApiHealthTest");
        services.AddHttpClient("TestRail", (sp, client) =>
        {
            var configured = sp.GetRequiredService<IOptions<TestRailOptions>>().Value.RequestTimeoutSeconds;
            var seconds = configured > 0 ? configured : TestRailOptions.DefaultRequestTimeoutSeconds;
            client.Timeout = TimeSpan.FromSeconds(seconds);
        });
        services.AddSingleton<ITestRailApiClient, TestRailApiClient>();
        services.AddSingleton<ITestRailPublisher, TestRailPublisher>();
        services.AddHostedService<TestRailStartupCheckService>();

        // After scenario and API-health startup recovery, so in-flight runs are already
        // cancelled or deleted before a batch decides it will not resume them.
        services.AddSingleton<IReportBatchStore, MongoReportBatchStore>();
        services.AddSingleton<IReportBatchSettingsStore, MongoReportBatchSettingsStore>();
        services.AddSingleton<IReportBatchRunGateway, AutomationRunManagerBatchGateway>();
        services.AddSingleton<IReportBatchEhrLookup, CatalogReportBatchEhrLookup>();
        services.AddSingleton<ReportBatchDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<ReportBatchDispatcher>());

        return new LinkAutomationEngineStatus { Ready = true };
    }

    private static string? NamedEhrConfigurationProblem(IConfiguration configuration)
    {
        var entries = new List<EhrSystemEntry>();
        try
        {
            configuration.GetSection(EhrSystemCatalog.SectionPath).Bind(entries);
            if (entries.Count == 0)
                return null;

            _ = EhrSystemCatalog.SelectDefault(EhrSystemCatalog.Validate(entries));
            return null;
        }
        catch (Exception ex)
        {
            return "The named EHR systems are not configured correctly. " + ex.Message;
        }
    }

    private static LinkAutomationEngineStatus NotReady(string message) =>
        new()
        {
            Ready = false,
            Message = message
        };

    private static string NormalizeLocalConnectionString(string connectionString)
    {
        if (!connectionString.Contains("localhost:17017", StringComparison.OrdinalIgnoreCase)
            && !connectionString.Contains("127.0.0.1:17017", StringComparison.OrdinalIgnoreCase))
        {
            return connectionString;
        }

        var hasReplicaSet = connectionString.Contains("replicaSet=", StringComparison.OrdinalIgnoreCase);
        var hasDirectConnection = connectionString.Contains("directConnection=", StringComparison.OrdinalIgnoreCase);
        if (hasReplicaSet && hasDirectConnection)
            return connectionString;

        var separator = connectionString.Contains('?') ? "&" : "?";
        if (!hasReplicaSet)
        {
            connectionString += $"{separator}replicaSet=rs0";
            separator = "&";
        }

        if (!hasDirectConnection)
            connectionString += $"{separator}directConnection=true";

        return connectionString;
    }

    /// <summary>
    /// When named EHR systems are configured, host callers that still read
    /// <see cref="AutomationConfig"/> use the default system's endpoint.
    /// A per-run overlay replaces that for a run that names a different system.
    /// </summary>
    private static void ApplyDefaultEhrSystem(IConfiguration configuration, AutomationConfig config)
    {
        var entries = new List<EhrSystemEntry>();
        configuration.GetSection(EhrSystemCatalog.SectionPath).Bind(entries);
        if (entries.Count == 0)
            return;

        var selected = EhrSystemCatalog.SelectDefault(EhrSystemCatalog.Validate(entries));
        config.FhirServerBase = selected.FhirServerBase;
        config.FacilityFhirServerBase = selected.FacilityFhirServerBase;
        config.FhirServerOAuth = selected.OAuth;
        config.FhirServerBasicAuth = selected.BasicAuth;
    }
}

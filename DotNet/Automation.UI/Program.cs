using Automation.UI.Services;
using Link.UI.Services;
using Automation.UI.Services.TestRail;
using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Normalization.Engine;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Sdk.DependencyInjection;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using LantanaGroup.Link.Shared.Application.Services.Security.Token;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using MongoDB.Driver;
using System.Reflection;

var builder = WebApplication.CreateBuilder(args);

// -- Standard environment configuration (env vars, .env files, substitution) --
builder.Configuration.AddStandardEnvironmentConfiguration();

// -- External configuration (Azure App Configuration when deployed) --
var externalConfigSource = builder.Configuration
    .GetSection("ExternalConfigurationSource")
    .Get<string>();

if (!string.IsNullOrEmpty(externalConfigSource))
{
    var serviceName = builder.Configuration
        .GetSection("ServiceInformation:ServiceName")
        .Get<string>() ?? "Link Automation UI";

    // Tenant validates facility ids from FacilityIdSettings:NumericOnlyFacilityId.
    // An unlabeled row is already loaded for every service. This adds the Tenant
    // label for that one key so a Tenant-labeled row overrides it here too.
    builder.AddExternalConfiguration(
        serviceName,
        FacilityIdFormatSettings.TenantOverrideLabels());
}

// -- Bind options --
builder.Services.Configure<AutomationConfig>(builder.Configuration.GetSection("Automation"));
builder.Services.Configure<FacilityIdFormatSettings>(builder.Configuration.GetSection(FacilityIdFormatSettings.SectionName));
builder.Services.Configure<LeftoverRunCleanupOptions>(builder.Configuration.GetSection(LeftoverRunCleanupOptions.SectionName));
builder.Services.Configure<ImportedBundleBlobStorageSettings>(builder.Configuration.GetSection(ImportedBundleBlobStorageSettings.Key));

var lokiUrl = builder.Configuration["Loki:Url"];
if (string.IsNullOrWhiteSpace(lokiUrl))
{
    throw new InvalidOperationException("Loki:Url is required.");
}

var lokiAppLabel = builder.Configuration["Loki:App"];
if (string.IsNullOrWhiteSpace(lokiAppLabel))
{
    throw new InvalidOperationException("Loki:App is required.");
}

builder.Services.PostConfigure<AutomationConfig>(cfg =>
{
    cfg.LokiBaseUrl = lokiUrl.TrimEnd('/');
    cfg.LokiAppLabel = lokiAppLabel.Trim();
});

var kafkaConnection = builder.Configuration.GetRequiredSection(KafkaConstants.SectionName).Get<KafkaConnection>()
                      ?? throw new InvalidOperationException($"{KafkaConstants.SectionName} configuration is required.");

if (kafkaConnection.BootstrapServers.Count == 0)
    throw new InvalidOperationException($"{KafkaConstants.SectionName}:BootstrapServers must include at least one broker.");

builder.Services.AddSingleton(kafkaConnection);

builder.Services.Configure<ServiceRegistry>(builder.Configuration.GetSection(ServiceRegistry.ConfigSectionName));
builder.Services.Configure<LinkTokenServiceSettings>(builder.Configuration.GetSection("LinkTokenService"));

// -- Token services required by LinkSdk service clients for service-to-service calls --
builder.Services.AddSingleton<ICreateSystemToken, CreateSystemToken>();

// -- Link bearer token configuration for inter-service calls via LinkSdk --
var useBearerForServiceCalls = builder.Configuration.GetValue<bool?>("Authentication:UseBearerForServiceCalls") ?? true;

builder.Services.Configure<BackendAuthenticationServiceExtension.LinkBearerServiceOptions>(opts =>
{
    opts.AllowAnonymous = !useBearerForServiceCalls;
});

// External authentication is handled at the infrastructure layer (domain-level
// OAuth2 via reverse proxy / gateway). The app itself does not enforce
// inbound authentication -- all authorization policies are pass-through.
//
// To avoid exposing the UI when deployed somewhere *without* that upstream
// authentication in place, anonymous access is gated by an opt-in flag that
// mirrors the convention used by `Admin.BFF` and other Link services
// (`Authentication:EnableAnonymousAccess`, default = false). When the flag is
// false, a terminal short-circuit middleware below returns 503 for all
// non-health requests, so a misconfigured deployment fails closed rather than
// serving the UI anonymously.
var allowAnonymousAccess = builder.Configuration
    .GetValue<bool>("Authentication:EnableAnonymousAccess");

const string ApiBearerPolicyName = "ApiBearerPolicy";
const string ApiBearerSchemeName = "ApiBearer";
const string ApiBearerConfigSection = "Authentication:ApiBearer";

var apiBearerEnabled = builder.Configuration.GetValue<bool>($"{ApiBearerConfigSection}:Enabled");
var apiBearerAuthority = builder.Configuration[$"{ApiBearerConfigSection}:Authority"];
var apiBearerAudience = builder.Configuration[$"{ApiBearerConfigSection}:Audience"];

static IReadOnlyCollection<string> BuildValidAudiences(string configuredAudience)
{
    var normalized = configuredAudience.Trim().TrimEnd('/');
    var audiences = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        normalized
    };

    const string ApiUriPrefix = "api://";
    if (normalized.StartsWith(ApiUriPrefix, StringComparison.OrdinalIgnoreCase))
    {
        var rawAudience = normalized[ApiUriPrefix.Length..].TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(rawAudience))
            audiences.Add(rawAudience);
    }
    else
    {
        audiences.Add($"{ApiUriPrefix}{normalized}");
    }

    return audiences;
}

if (apiBearerEnabled)
{
    if (string.IsNullOrWhiteSpace(apiBearerAuthority) || string.IsNullOrWhiteSpace(apiBearerAudience))
    {
        throw new InvalidOperationException(
            $"{ApiBearerConfigSection} is enabled but {ApiBearerConfigSection}:Authority/{ApiBearerConfigSection}:Audience are not configured.");
    }

    builder.Services
        .AddAuthentication()
        .AddJwtBearer(ApiBearerSchemeName, options =>
        {
            var validAudiences = BuildValidAudiences(apiBearerAudience);

            options.Authority = apiBearerAuthority;
            options.Audience = apiBearerAudience;
            options.RequireHttpsMetadata = true;
            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidAudiences = validAudiences,
            };
        });
}

builder.Services.AddAuthorization(options =>
{
    options.DefaultPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAssertion(_ => true)
        .Build();

    if (apiBearerEnabled)
    {
        options.AddPolicy(ApiBearerPolicyName, policy =>
        {
            policy.AddAuthenticationSchemes(ApiBearerSchemeName);
            policy.RequireAuthenticatedUser();
        });
    }
    else
    {
        options.AddPolicy(ApiBearerPolicyName, policy => policy.RequireAssertion(_ => true));
    }
});

// -- LinkSdk service clients (all resolve URLs from ServiceRegistry) --
builder.Services.AddLinkSdk();

// -- MongoDB persistence --
// Keys match Azure App Configuration: MongoDB:ConnectionString (shared, no label)
// and MongoDB:DatabaseName (per-service via label "Link Automation UI").
// In deployed environments these come from Key Vault references via App Config.
var mongoConnectionString = builder.Configuration.GetValue<string>("MongoDB:ConnectionString");
var mongoDatabaseName = builder.Configuration.GetValue<string>("MongoDB:DatabaseName");

// For local host access to Docker Mongo replica-set (rs0), ensure required query params exist.
if (!string.IsNullOrWhiteSpace(mongoConnectionString)
    && (mongoConnectionString.Contains("localhost:17017", StringComparison.OrdinalIgnoreCase)
        || mongoConnectionString.Contains("127.0.0.1:17017", StringComparison.OrdinalIgnoreCase)))
{
    var hasReplicaSet = mongoConnectionString.Contains("replicaSet=", StringComparison.OrdinalIgnoreCase);
    var hasDirectConnection = mongoConnectionString.Contains("directConnection=", StringComparison.OrdinalIgnoreCase);
    if (!hasReplicaSet || !hasDirectConnection)
    {
        var separator = mongoConnectionString.Contains('?') ? "&" : "?";
        if (!hasReplicaSet)
        {
            mongoConnectionString += $"{separator}replicaSet=rs0";
            separator = "&";
        }

        if (!hasDirectConnection)
            mongoConnectionString += $"{separator}directConnection=true";
    }
}

var mongoUrl = new MongoUrl(mongoConnectionString);
var mongoClientSettings = MongoClientSettings.FromUrl(mongoUrl);

builder.Services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoClientSettings));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(mongoDatabaseName));

var dataProtectionApplicationName = builder.Configuration.GetValue<string>("DataProtection:ApplicationName")
    ?? $"Link.Automation.UI:{builder.Environment.EnvironmentName}";
var dataProtectionKeyCollectionName = builder.Configuration.GetValue<string>("DataProtection:KeyCollectionName")
    ?? "automation_data_protection_keys";

builder.Services.AddSingleton(new MongoDataProtectionOptions
{
    ApplicationName = dataProtectionApplicationName,
    KeyCollectionName = dataProtectionKeyCollectionName
});
builder.Services.AddSingleton<MongoDataProtectionXmlRepository>();
builder.Services.AddDataProtection()
    .SetApplicationName(dataProtectionApplicationName);
builder.Services.AddOptions<KeyManagementOptions>()
    .Configure<MongoDataProtectionXmlRepository>((options, repository) =>
    {
        options.XmlRepository = repository;
    });

builder.Services.AddSingleton<MongoIndexManager>();
builder.Services.AddSingleton<IImportedBundleContentStore, AzureBlobImportedBundleContentStore>();
builder.Services.AddSingleton<ISnapshotPayloadStore, AzureBlobSnapshotPayloadStore>();
builder.Services.AddSingleton<LantanaGroup.Automation.Generation.IGeneratedPatientTemplateCache, MongoGeneratedPatientTemplateCache>();
builder.Services.AddSingleton<GeneratedTemplateCacheVersionStore>();
builder.Services.AddSingleton<IGeneratedTemplateCacheVersionLookup>(sp => sp.GetRequiredService<GeneratedTemplateCacheVersionStore>());
builder.Services.AddSingleton<GeneratedPatientBundleReplayService>();
builder.Services.AddSingleton<ImportedBundleExecutionResolver>();
builder.Services.AddSingleton<ISnapshotStore, MongoSnapshotStore>();
builder.Services.AddSingleton<ICleanupSettingsStore, MongoCleanupSettingsStore>();
builder.Services.AddSingleton<ICleanupReportStore, MongoCleanupReportStore>();
builder.Services.AddSingleton<IScenarioStore, MongoScenarioStore>();
builder.Services.AddSingleton<IQueryPlanTemplateStore, MongoQueryPlanTemplateStore>();
builder.Services.AddSingleton<IMeasureTemplateStore, MongoMeasureTemplateStore>();
builder.Services.AddSingleton<INormalizationStore, MongoNormalizationStore>();
builder.Services.AddSingleton<IOrganizationResourceMapTemplateStore, MongoOrganizationResourceMapTemplateStore>();
builder.Services.AddSingleton<IPatientConfigurationStore, MongoPatientConfigurationStore>();
builder.Services.AddSingleton<IFacilityTemplateStore, MongoFacilityTemplateStore>();
builder.Services.AddSingleton<IGenerationCatalogStore, MongoGenerationCatalogStore>();
builder.Services.AddHttpClient("TerminologyLookup");
builder.Services.AddSingleton<ITerminologyCodeLookup, TerminologyCodeLookup>();
builder.Services.AddNormalizationEngine();
builder.Services.AddSingleton<Automation.UI.Services.ConfigurationGeneration.BundleConfigurationGenerationService>();
builder.Services.AddSingleton<IApiHealthRunStore, MongoApiHealthRunStore>();

// -- API Health test suites --
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.AdminBffTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.AccountServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.AuditServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.CensusServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.DataAcquisitionTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.DmrpTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.MeasureEvalTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.NormalizationTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.QueryDispatchTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.ReportServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.SubmissionServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.TenantServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.TerminologyServiceTestSuite>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.ValidationServiceTestSuite>();

var enableAdminBffAuthSuite = builder.Configuration.GetValue<bool>("ApiHealth:EnableAdminBffAuthSuite");
if (enableAdminBffAuthSuite)
{
    builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.TestSuites.IServiceTestSuite, Automation.UI.Services.ApiHealth.TestSuites.AdminBffAuthTestSuite>();
}

builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.ApiEndpointRegistry>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.ApiHealthExecutionRunManager>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.Seeding.IApiHealthSeedContextAccessor, Automation.UI.Services.ApiHealth.Seeding.ApiHealthSeedContextAccessor>();
builder.Services.AddSingleton<Automation.UI.Services.ApiHealth.Seeding.IApiHealthSeedOrchestrator, Automation.UI.Services.ApiHealth.Seeding.ApiHealthSeedOrchestrator>();
builder.Services.AddHostedService<ScenarioRunStartupRecoveryService>();
builder.Services.AddHostedService<PatientBundleExternalizationMigrationService>();
builder.Services.AddHostedService<Automation.UI.Services.ApiHealth.ApiHealthStartupRecoveryService>();
builder.Services.AddHttpClient("ApiHealthTest");
// Read by TestRailOptionsBinder rather than the default binder so a malformed value turns
// publishing off with a startup warning instead of stopping the service.
builder.Services.AddOptions<TestRailOptions>()
    .Configure<IConfiguration>((options, configuration) =>
        TestRailOptionsBinder.Bind(configuration.GetSection(TestRailOptions.SectionName), options));
builder.Services.AddHttpClient("TestRail", (sp, client) =>
{
    var configured = sp.GetRequiredService<IOptions<TestRailOptions>>().Value.RequestTimeoutSeconds;
    var seconds = configured > 0 ? configured : TestRailOptions.DefaultRequestTimeoutSeconds;
    client.Timeout = TimeSpan.FromSeconds(seconds);
});
builder.Services.AddSingleton<ITestRailApiClient, TestRailApiClient>();
builder.Services.AddSingleton<ITestRailPublisher, TestRailPublisher>();
builder.Services.AddHostedService<TestRailStartupCheckService>();
builder.Services.AddHealthChecks();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor
        | ForwardedHeaders.XForwardedProto
        | ForwardedHeaders.XForwardedHost;

    // In container/cloud proxy scenarios, allow forwarded headers from the front-end proxy.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// -- Pipeline data reader (scoped so each poller gets its own) --
builder.Services.AddScoped<PipelineDataReader>();

// -- Seed system scenarios and query plan templates --
builder.Services.AddHostedService<PatientConfigurationSeedService>();
builder.Services.AddHostedService<ScenarioSeedService>();
builder.Services.AddHostedService<MeasureTemplateSeedService>();
builder.Services.AddHostedService<QueryPlanTemplateSeedService>();
builder.Services.AddHostedService<NormalizationSuiteSeedService>();
builder.Services.AddHostedService<OrganizationResourceMapTemplateSeedService>();
builder.Services.AddHostedService<FacilityTemplateSeedService>();
builder.Services.AddHostedService<GenerationCatalogSeedService>();

// Allow large imported-patient bundle uploads in the Automation UI.
builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = long.MaxValue;
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartHeadersLengthLimit = int.MaxValue;
});

// -- Seed synthetic runs for dashboard verification.
//    Gated on config (Dashboard:SeedFakeRuns). Used for Debugging Dashbhoard.
if (builder.Configuration.GetValue<bool?>("Dashboard:SeedFakeRuns") ?? false)
{
    builder.Services.AddHostedService<DashboardSeedService>();
}

// -- MVC + SignalR --
builder.Services.AddControllersWithViews()
    .AddJsonOptions(opts =>
    {
        opts.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
    });
builder.Services.AddProblemDetails(options =>
{
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Automation.UI API",
        Version = "v1",
        Description = "Service-to-service automation run APIs. Metrics endpoints read Mongo snapshots and do not query Prometheus."
    });
});
builder.Services.AddSignalR();

var assemblyVersion = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
    ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString()
    ?? "0.0.0";
builder.Services.AddLinkTelemetry(builder.Configuration, options =>
{
    options.Environment = builder.Environment;
    options.ServiceName = builder.Configuration["ServiceInformation:ServiceConfigName"] ?? "AutomationUI";
    options.ServiceVersion = assemblyVersion;
});
builder.Services.AddSingleton<IAutomationUiMetrics, AutomationUiServiceMetrics>();
builder.Services.AddSingleton<IRunMetricsStore, MongoRunMetricsStore>();
builder.Services.AddSingleton<IMetricsBenchmarkStore, MongoMetricsBenchmarkStore>();
builder.Services.PostConfigure<TelemetrySettings>(settings =>
{
    settings.PrometheusQueryEndpoint = PrometheusHistogramClient.ResolveQueryEndpoint(settings.PrometheusQueryEndpoint);
});
builder.Services.AddHttpClient<IPrometheusHistogramClient, PrometheusHistogramClient>((sp, client) =>
{
    var endpoint = sp.GetRequiredService<IOptions<TelemetrySettings>>().Value.PrometheusQueryEndpoint;
    if (!string.IsNullOrWhiteSpace(endpoint))
        client.BaseAddress = new Uri(endpoint.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddTransient<IRunMetricsSnapshotService, RunMetricsSnapshotService>();
builder.Services.AddTransient<ILiveProcessUtilizationService, LiveProcessUtilizationService>();
builder.Services.AddSingleton<RunSnapshotOrchestrator>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RunSnapshotOrchestrator>());
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddPipelineAbortRegistry(builder.Configuration);
builder.Services.AddSingleton<LeftoverRunCleanupService>();
builder.Services.AddSingleton<ILeftoverRunCleanup>(sp => sp.GetRequiredService<LeftoverRunCleanupService>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<LeftoverRunCleanupService>());
builder.Services.AddSingleton<ILivePatientEventInjector, LivePatientEventInjector>();
builder.Services.AddSingleton(sp => EhrSystemCatalog.LegacyOnly(sp.GetRequiredService<IOptionsMonitor<AutomationConfig>>()));
builder.Services.AddSingleton<IAutomationRunManager, AutomationRunManager>();
builder.Services.AddSingleton<MetricsRunPresenter>();
builder.Services.AddSingleton<PatientReplacementManager>();
builder.Services.AddSingleton<IRunExportService, RunExportService>();

AutomationSerilog.Use(builder);

builder.Services.AddApiProblemDetails("/api");
var app = builder.Build();

TestRailStartupReport.Log(app.Logger, app.Services.GetRequiredService<IOptions<TestRailOptions>>().Value);

// -- Ensure MongoDB indexes (Cosmos DB compatible) --
app.Services.GetRequiredService<MongoIndexManager>().EnsureAllIndexes();

// -- Respect reverse-proxy forwarded headers before redirect/auth logic --
app.UseForwardedHeaders();

app.UseWhen(
    ctx => ctx.Request.Path.StartsWithSegments("/api"),
    api => api.UseApiProblemDetails());

// -- Anonymous-access guard --
// When Authentication:EnableAnonymousAccess is false (the default), the UI must
// not serve content because it has no built-in authentication. /health is
// exempted so infrastructure probes keep working. Operators opt in by setting
// the flag to true only after ensuring an upstream authenticating proxy is in
// place (as is done for the docker-compose deployment).
if (!allowAnonymousAccess)
{
    app.Logger.LogWarning(
        "Authentication:EnableAnonymousAccess is false. All non-health requests will be rejected with 503. " +
        "Set the flag to true only when deploying behind an authenticating proxy.");

    app.Use(async (context, next) =>
    {
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await next();
            return;
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        if (context.Request.Path.StartsWithSegments("/api"))
            return;

        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(
            "Link Automation UI is not configured to serve requests in this environment. " +
            "Set 'Authentication:EnableAnonymousAccess' to true only when deploying behind an authenticating proxy.");
    });
}
else
{
    app.Logger.LogInformation(
        "Authentication:EnableAnonymousAccess is true. The UI is accessible anonymously; " +
        "upstream authentication is assumed to be in place.");
}

if (!app.Environment.IsDevelopment())
{
    app.UseWhen(
        ctx => !ctx.Request.Path.StartsWithSegments("/api"),
        mvc => mvc.UseExceptionHandler("/Runs/Index"));
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();

app.UseSwagger();
app.UseSwaggerUI(c =>
{
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "Automation.UI API v1");
});

app.UseAuthentication();

app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Runs}/{action=Index}/{id?}");

app.MapHub<RunHub>("/hubs/runs");
app.MapHub<CleanupHub>("/hubs/cleanup");
app.MapHealthChecks("/health");

app.Run();

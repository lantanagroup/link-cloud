using Confluent.Kafka;
using HealthChecks.UI.Client;
using LantanaGroup.Link.Report.Application.Core;
using LantanaGroup.Link.Report.Application.Extensions;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Application.Serialization;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Listeners;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Extensions.Quartz;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Factories;
using LantanaGroup.Link.Shared.Application.Health;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Listeners;
using LantanaGroup.Link.Shared.Application.Middleware;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Mapping;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Swagger;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Domain.Repositories.Implementations;
using LantanaGroup.Link.Shared.Domain.Repositories.Interceptors;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.OpenApi;
using Serilog;
using Serilog.Enrichers.Span;
using Serilog.Exceptions;
using System.Reflection;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddStandardEnvironmentConfiguration();

RegisterServices(builder);
builder.Services.AddApiProblemDetails();
var app = builder.Build();
SetupMiddleware(app);

app.Run();

static void ConfigureLogging(WebApplicationBuilder builder)
{
    var loggerConfig = new LoggerConfiguration()
        .ReadFrom.Configuration(builder.Configuration)
        .Filter.ByExcluding("RequestPath like '/health%'")
        .Filter.ByExcluding("RequestPath like '/swagger%'")
        .Enrich.WithExceptionDetails()
        .Enrich.FromLogContext()
        .Enrich.WithSpan()
        .Enrich.With<ActivityEnricher>();

    Log.Logger = loggerConfig.CreateLogger();
    builder.Logging.AddSerilog();
}

static void RegisterServices(WebApplicationBuilder builder)
{


    var assemblyVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    // The external source must be in place before ServiceInformation is bound, or App Configuration
    // values for that section never reach the singleton the manifest Device is built from (LEGLINK-1420).
    builder.AddExternalConfiguration(ReportConstants.ServiceName);
    var serviceInformation = builder.SetupServiceInformation(ReportConstants.ServiceName, assemblyVersion);

    builder.WebHost.ConfigureKestrel(options =>
    {
        options.Limits.MaxRequestBodySize = 200 * 1024 * 1024; // Set limit to 200 MB
    });

    builder.Services.AddProblemDetailsService(options =>
    {
        options.Environment = builder.Environment;
        options.ServiceName = serviceInformation.ServiceConfigName;
        options.IncludeExceptionDetails = builder.Configuration.GetValue<bool>("ProblemDetails:IncludeExceptionDetails");
    });

    builder.Services.Configure<ServiceRegistry>(builder.Configuration.GetSection(ServiceRegistry.ConfigSectionName));
    var kafkaConnection = builder.Configuration.GetSection(KafkaConstants.SectionName).Get<KafkaConnection>();
    builder.Services.AddSingleton<KafkaConnection>(kafkaConnection);
    builder.Services.Configure<ConsumerSettings>(builder.Configuration.GetRequiredSection(nameof(ConsumerSettings)));
    builder.Services.Configure<CorsSettings>(builder.Configuration.GetSection(ConfigurationConstants.AppSettings.CORS));
    builder.Services.Configure<LinkTokenServiceSettings>(builder.Configuration.GetSection(ConfigurationConstants.AppSettings.LinkTokenService));
    builder.Services.Configure<BlobStorageSettings>(builder.Configuration.GetSection(BlobStorageSettings.Key));
    builder.Services.Configure<PatientAggregatorSettings>(builder.Configuration.GetSection(PatientAggregatorSettings.Key));

    string? connectionString = builder.Configuration.GetConnectionString("DatabaseConnection");

    var configureSqlRetry = builder.Configuration.CreateLinkSqlServerRetryConfiguration();
    builder.Services.AddDbContext<ReportDbContext>((sp, options) =>
    {
        var querySettings = builder.Configuration.GetRequiredSection(nameof(EnhancedQueryLoggingSettings)).Get<EnhancedQueryLoggingSettings>();

        if (string.IsNullOrEmpty(connectionString))
            throw new InvalidOperationException("Database connection string is null or empty.");

        if (querySettings != null && querySettings.EnableEnhancedQueryLogging)
        {
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            options.UseSqlServer(connectionString, configureSqlRetry)
                   .UseLoggerFactory(loggerFactory)
                   .EnableSensitiveDataLogging()
                   .AddLinkAuditInterceptor(sp);
        }
        else
        {
            options.UseSqlServer(connectionString, configureSqlRetry)
                   .AddLinkAuditInterceptor(sp);
        }
    });

    builder.Services.RegisterQuartzDatabase(connectionString);
    builder.Services.AddSingleton<IQuartzJobHelper, QuartzJobHelper>();

    builder.Services.AddHttpClient();

    builder.Services.AddTransient<IKafkaConsumerFactory<string, GenerateReportValue>, KafkaConsumerFactory<string, GenerateReportValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, ReportScheduledValue>, KafkaConsumerFactory<string, ReportScheduledValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, string>, KafkaConsumerFactory<string, string>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, DataAcquisitionRequestedValue>, KafkaConsumerFactory<string, DataAcquisitionRequestedValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, PatientEventValue>, KafkaConsumerFactory<string, PatientEventValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, ValidationCompleteValue>, KafkaConsumerFactory<string, ValidationCompleteValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<PayloadSubmittedKey, PayloadSubmittedValue>, KafkaConsumerFactory<PayloadSubmittedKey, PayloadSubmittedValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue>, KafkaConsumerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<Null, MeasureReportGeneratedValue>, KafkaConsumerFactory<Null, MeasureReportGeneratedValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<ResourceKey, MappingOutcomeEvaluatedValue>, KafkaConsumerFactory<ResourceKey, MappingOutcomeEvaluatedValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, RetentionCheckCompleteValue>,
                                  KafkaConsumerFactory<string, RetentionCheckCompleteValue>>();
    builder.Services.AddTransient<IKafkaConsumerFactory<string, RetentionCheckRequestedValue>,
                                  KafkaConsumerFactory<string, RetentionCheckRequestedValue>>();

    builder.Services.AddTransient<IRetryModelFactory, RetryModelFactory>();

    builder.Services.RegisterKafkaProducers(kafkaConnection);

    builder.Services.AddTransient<IKafkaProducerFactory<string, ReportScheduledValue>, KafkaProducerFactory<string, ReportScheduledValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<string, PatientEventValue>, KafkaProducerFactory<string, PatientEventValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<string, GenerateReportValue>, KafkaProducerFactory<string, GenerateReportValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<string, ValidationCompleteValue>, KafkaProducerFactory<string, ValidationCompleteValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<PayloadSubmittedKey, PayloadSubmittedValue>, KafkaProducerFactory<PayloadSubmittedKey, PayloadSubmittedValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue>, KafkaProducerFactory<ReportStatusUpdatedKey, ReportStatusUpdatedValue>>();
    builder.Services.AddTransient<IKafkaProducerFactory<string, AuditEventMessage>, KafkaProducerFactory<string, AuditEventMessage>>();
    builder.Services.AddTransient<IKafkaProducerFactory<Null, MeasureReportGeneratedValue>, KafkaProducerFactory<Null, MeasureReportGeneratedValue>>();

    // The MappingOutcomeEvaluated dead-letter handler republishes with the consumed key type.
    builder.Services.AddTransient<IKafkaProducerFactory<ResourceKey, string>, KafkaProducerFactory<ResourceKey, string>>();

    // Required by the typed dead-letter and transient handlers on MappingOutcomeListener: both take an
    // IKafkaProducerFactory<K, V> to republish onto the -Error and -Retry topics. Without it the listener
    // cannot be constructed and the service fails at startup.
    builder.Services.AddTransient<IKafkaProducerFactory<ResourceKey, MappingOutcomeEvaluatedValue>, KafkaProducerFactory<ResourceKey, MappingOutcomeEvaluatedValue>>();

    // Republishes a failed RetentionCheckComplete onto its -Error and -Retry topics.
    builder.Services.AddTransient<IKafkaProducerFactory<string, RetentionCheckCompleteValue>,
                                  KafkaProducerFactory<string, RetentionCheckCompleteValue>>();

    // Republishes a failed RetentionCheckRequested onto its -Error and -Retry topics.
    builder.Services.AddTransient<IKafkaProducerFactory<string, RetentionCheckRequestedValue>,
                                  KafkaProducerFactory<string, RetentionCheckRequestedValue>>();

    builder.Services.AddTransient<IEntityRepository<ReportSchedule>, EntityRepository<ReportSchedule, ReportDbContext>>();
    builder.Services.AddTransient<IEntityRepository<ReportEntry>, EntityRepository<ReportEntry, ReportDbContext>>();
    builder.Services.AddTransient<IEntityRepository<ReportPopulation>, EntityRepository<ReportPopulation, ReportDbContext>>();
    builder.Services.AddTransient<IEntityRepository<ReportResource>, EntityRepository<ReportResource, ReportDbContext>>();
    builder.Services.AddTransient<IEntityRepository<GroupPopulation>, EntityRepository<GroupPopulation, ReportDbContext>>();
    builder.Services.AddTransient<IEntityRepository<MeasureReportPopulation>, EntityRepository<MeasureReportPopulation, ReportDbContext>>();
    builder.Services.AddTransient<IDatabase, Database>();

    builder.Services.AddTransient<IReportScheduledManager, ReportScheduledManager>();
    builder.Services.AddTransient<IReportEntryManager, ReportEntryManager>();
    builder.Services.AddTransient<IReportPopulationManager, ReportPopulationManager>();
    builder.Services.AddTransient<IReportResourceManager, ReportResourceManager>();
    builder.Services.AddTransient<IReportEntryMappingOutcomeManager, ReportEntryMappingOutcomeManager>();
    builder.Services.AddTransient<IReportStatusManager, ReportStatusManager>();
    builder.Services.TryAddSingleton(TimeProvider.System);
    builder.Services.TryAddSingleton(StuckReportSettings.FromConfiguration(builder.Configuration));
    builder.Services.AddTransient<IRetentionCleanupManager, RetentionCleanupManager>();
    builder.Services.AddTransient<IRetentionEligibilityQuery, RetentionEligibilityQuery>();
    builder.Services.AddTransient<IRetentionRunQuery, RetentionRunQuery>();
    builder.Services.AddSingleton<IRetentionRunLock, RetentionRunLock>();
    builder.Services.AddScoped<IManualRetentionRun, ManualRetentionRun>();

    // The shared auditing, registered the way every service with a context registers it. Today only the
    // retention audit trail uses it, for the publisher: no Report endpoint is marked auditable yet, so the
    // property-change interceptor attached to ReportDbContext above has nothing to record.
    builder.Services.AddLinkAuditing<ReportDbContext>();
    builder.Services.AddScoped<IRetentionAuditTrail, RetentionAuditTrail>();

    // Report's own part in a retention cleanup, as one of its participants.
    builder.Services.AddSingleton(RetentionParticipantSettings.FromConfiguration(builder.Configuration));
    builder.Services.AddTransient<IReportRetentionScrubber, ReportRetentionScrubber>();
    builder.Services.AddSingleton<RetentionCheckCompleteProducer>();
    builder.Services.AddSingleton(sp => sp
        .GetRequiredService<IKafkaProducerFactory<string, RetentionCheckCompleteValue>>()
        .CreateProducer(new ProducerConfig()));

    builder.Services.AddPipelineAbortRegistry(builder.Configuration);

    bool allowAnonymousAccess = builder.Configuration.GetValue<bool>("Authentication:EnableAnonymousAccess");
    builder.Services.AddLinkBearerServiceAuthentication(options =>
    {
        options.Environment = builder.Environment;
        options.AllowAnonymous = allowAnonymousAccess;
        options.Authority = builder.Configuration.GetValue<string>("Authentication:Schemas:LinkBearer:Authority");
        options.ValidateToken = builder.Configuration.GetValue<bool>("Authentication:Schemas:LinkBearer:ValidateToken");
        options.ProtectKey = builder.Configuration.GetValue<bool>("DataProtection:Enabled");
        options.SigningKey = builder.Configuration.GetValue<string>("LinkTokenService:SigningKey");
    });

    builder.Services.AddControllers().AddJsonOptions(options =>
    {
        LinkFhirSerializerOptions.ConfigurePermissiveFhirDeserialization(options.JsonSerializerOptions);
        options.JsonSerializerOptions.Converters.Add(new JsonDateTimeConverter());
        options.JsonSerializerOptions.Converters.Add(new JsonNullableDateTimeConverter());
    });

    var kafkaHealthOptions = new KafkaHealthCheckConfiguration(kafkaConnection, serviceInformation.ServiceConfigName).GetHealthCheckOptions();
    builder.Services.AddHealthChecks()
        .AddCheck<DatabaseHealthCheck<ReportDbContext>>(HealthCheckNames.SqlServerDatabase)
        .AddKafka(kafkaHealthOptions, HealthCheckType.Kafka.ToString())
        .AddKafkaListenersHealthCheck(builder.Configuration);

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(c =>
    {
        if (!allowAnonymousAccess)
        {
            c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
            {
                Description = $"Authorization using JWT",
                Name = "Authorization",
                Type = SecuritySchemeType.Http,
                BearerFormat = "JWT",
                In = ParameterLocation.Header,
                Scheme = JwtBearerDefaults.AuthenticationScheme
            });

            c.AddSecurityRequirement(document => new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("Bearer", document)] = []
            });
        }

        var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        c.IncludeXmlComments(xmlPath);
        c.DocumentFilter<HealthChecksFilter>();

        // Schedule summaries expose both enums named ReportStatus. Keep the existing schema ID.
        var defaultSchemaId = c.SchemaGeneratorOptions.SchemaIdSelector;
        c.CustomSchemaIds(type => type == typeof(LifecycleReportStatus) ? "LifecycleReportStatus" : defaultSchemaId(type));

        // IncludeXmlComments documents types, methods and properties but never enum members, so an enum
        // reaches the spec as a bare list of integers. This adds their names and documentation.
        c.SchemaFilter<EnumDescriptionSchemaFilter>();
    });


    builder.Services.AddSingleton(new RetryListenerSettings(serviceInformation.ServiceConfigName, [
            KafkaTopic.ReportScheduledRetry.GetStringValue(),
            KafkaTopic.MeasureReportGeneratedRetry.GetStringValue(),
            KafkaTopic.PatientEventRetry.GetStringValue(),
            KafkaTopic.GenerateReportRequestedRetry.GetStringValue(),
            KafkaTopic.PayloadSubmittedRetry.GetStringValue(),
            KafkaTopic.ReportStatusUpdatedRetry.GetStringValue(),
            KafkaTopic.ValidationCompleteRetry.GetStringValue(),
            KafkaTopic.MappingOutcomeEvaluatedRetry.GetStringValue(),
            KafkaTopic.RetentionCheckCompleteRetry.GetStringValue(),
            KafkaTopic.RetentionCheckRequestedRetry.GetStringValue(),
        ]));

    // Reconcile the recurring jobs before RetryScheduleService starts the shared scheduler.
    builder.Services.AddRetentionSchedule(builder.Configuration);
    builder.Services.AddHostedService<ReportScheduleStatusRollupHostedService>();
    builder.Services.AddHostedService<RetryScheduleService>();
    builder.Services.AddHostedService<RetryListener>();
    builder.Services.AddHostedService<GenerateReportListener>();
    builder.Services.AddHostedService<ReportScheduledListener>();
    builder.Services.AddHostedService<PatientEventListener>();
    builder.Services.AddHostedService<ValidationCompleteListener>();
    builder.Services.AddHostedService<PayloadSubmittedListener>();
    builder.Services.AddHostedService<ReportStatusUpdatedListener>();
    builder.Services.AddHostedService<MeasureReportGeneratedListener>();
    builder.Services.AddHostedService<MappingOutcomeListener>();
    builder.Services.AddHostedService<RetentionCheckCompleteListener>();
    builder.Services.AddHostedService<RetentionCheckRequestedListener>();

    builder.Services.AddTransient<PatientAggregator>();
    builder.Services.AddTransient<MeasureReportAggregator>();
    builder.Services.AddTransient<ReportManifestProducer>();
    builder.Services.AddTransient<SubmitPayloadProducer>();
    builder.Services.AddTransient<ReadyForValidationProducer>();
    builder.Services.AddTransient<DataAcquisitionRequestedProducer>();
    builder.Services.AddTransient<ITenantApiService, TenantApiService>();
    builder.Services.AddTransient<IDataAcquisitionSummaryClient, DataAcquisitionSummaryClient>();
    builder.Services.AddSingleton<BlobStorageService>();
    builder.Services.AddSingleton<IInternalReportStorage>(sp => sp.GetRequiredService<BlobStorageService>());

    builder.Services.AddTransient<AuditableEventOccurredProducer>();

    builder.Services.AddSingleton<UpdateBaseEntityInterceptor>();
    builder.Services.AddSingleton(typeof(IExceptionLogger<>), typeof(ExceptionLogger<>));
    builder.Services.AddSingleton(typeof(ITransientExceptionHandler<,,>), typeof(TransientExceptionHandler<,,>));
    builder.Services.AddSingleton(typeof(IDeadLetterExceptionHandler<,,>), typeof(DeadLetterExceptionHandler<,,>));

    ConfigureLogging(builder);

    builder.Services.AddLinkCorsService(options =>
    {
        options.Environment = builder.Environment;
    });

    builder.Services.AddLinkTelemetry(builder.Configuration, options =>
    {
        options.Environment = builder.Environment;
        options.ServiceName = ReportConstants.ServiceName;
        options.ServiceVersion = serviceInformation.Version;
    });

    builder.Services.AddSingleton<IReportServiceMetrics, ReportServiceMetrics>();
}

static void SetupMiddleware(WebApplication app)
{
    app.UseApiProblemDetails();

    app.AutoMigrateEF<ReportDbContext>();

    // Report still starts with an invalid threshold; the stuck report warning then uses the default.
    app.Services.GetRequiredService<StuckReportSettings>().LogIfInvalid(app.Logger);
    app.Services.GetRequiredService<RetentionParticipantSettings>().LogIfInvalid(app.Logger);

    app.ConfigureSwagger();
    app.MapHealthChecks("/health", new HealthCheckOptions
    {
        ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse
    });
    app.MapLivenessHealthChecks(UIResponseWriter.WriteHealthCheckUIResponse);
    app.MapInfo(Assembly.GetExecutingAssembly(), app.Configuration, "report");

    app.UseRouting();
    app.UseCors(CorsSettings.DefaultCorsPolicyName);

    var allowAnonymousAccess = app.Configuration.GetValue<bool>("Authentication:EnableAnonymousAccess");
    if (!allowAnonymousAccess)
    {
        app.UseAuthentication();
        app.UseMiddleware<UserScopeMiddleware>();
    }
    app.UseAuthorization();

    app.MapControllers();
}

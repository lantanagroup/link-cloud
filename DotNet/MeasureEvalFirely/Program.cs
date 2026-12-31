using System.Reflection;
using Azure.Storage.Blobs;
using Confluent.Kafka;
using HealthChecks.UI.Client;
using LantanaGroup.Link.MeasureEvalFirely.Configuration;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.MeasureEvalFirely.Listeners;
using LantanaGroup.Link.MeasureEvalFirely.Measurement;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.MeasureEvalFirely.Services;
using LantanaGroup.Link.Sdk.DependencyInjection;
using LantanaGroup.Link.Shared.Application.Error.Handlers;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Factories;
using LantanaGroup.Link.Shared.Application.Health;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Enrichers.Span;
using Serilog.Exceptions;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddStandardEnvironmentConfiguration();
RegisterServices(builder);

var app = builder.Build();
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = UIResponseWriter.WriteHealthCheckUIResponse });
app.MapLivenessHealthChecks(UIResponseWriter.WriteHealthCheckUIResponse);
app.MapInfo(Assembly.GetExecutingAssembly(), app.Configuration, "measureeval-firely");
if (app.Services.GetRequiredService<EvaluationMeasurement>().IsEnabled)
{
    // The heap in use after a full collection. For MeasureEval, jcmd tells it.
    app.MapGet("/api/measureeval-firely/heap", () => new { usedBytes = GC.GetTotalMemory(forceFullCollection: true) });
}

app.AutoMigrateEF<MeasureEvalFirelyDbContext>();
app.Run();

static void RegisterServices(WebApplicationBuilder builder)
{
    var (services, configuration) = (builder.Services, builder.Configuration);
    builder.AddExternalConfiguration(MeasureEvalFirelySettings.ServiceName);

    var version = Assembly.GetExecutingAssembly()
                          .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
    builder.SetupServiceInformation(MeasureEvalFirelySettings.ServiceName, version);

    // Serilog writes to the console too. With the default providers, every message appears there twice.
    builder.Logging.ClearProviders();
    builder.Logging.AddSerilog();
    Log.Logger = new LoggerConfiguration()
                 .ReadFrom.Configuration(configuration)
                 .Filter.ByExcluding("RequestPath like '/health%'")
                 .Enrich.WithExceptionDetails()
                 .Enrich.FromLogContext()
                 .Enrich.WithSpan()
                 .Enrich.With<ActivityEnricher>()
                 .CreateLogger();

    services.Configure<MeasureEvalFirelySettings>(configuration.GetSection(MeasureEvalFirelySettings.SectionName));
    services.Configure<MeasurementSettings>(configuration.GetSection(MeasurementSettings.SectionName));
    services.Configure<InternalBlobStorageSettings>(configuration.GetSection(InternalBlobStorageSettings.SectionName));
    services.Configure<ServiceRegistry>(configuration.GetSection(ServiceRegistry.ConfigSectionName));
    services.Configure<LinkTokenServiceSettings>(configuration.GetSection(ConfigurationConstants.AppSettings.LinkTokenService));
    services.AddSingleton(TimeProvider.System);

    // Report is asked where to store a patient's file.
    services.AddHttpClient();
    services.AddLinkBearerServiceAuthentication(options =>
    {
        options.Environment = builder.Environment;
        options.AllowAnonymous = configuration.GetValue<bool>("Authentication:EnableAnonymousAccess");
        options.Authority = configuration.GetValue<string>("Authentication:Schemas:LinkBearer:Authority");
        options.ValidateToken = configuration.GetValue<bool>("Authentication:Schemas:LinkBearer:ValidateToken");
        options.ProtectKey = configuration.GetValue<bool>("DataProtection:Enabled");
        options.SigningKey = configuration.GetValue<string>("LinkTokenService:SigningKey");
    });
    services.AddLinkSdk();

    var connectionString = configuration.GetConnectionString(ConfigurationConstants.DatabaseConnections.DatabaseConnection);
    var configureSqlRetry = configuration.CreateLinkSqlServerRetryConfiguration();
    services.AddDbContext<MeasureEvalFirelyDbContext>(options => options.UseSqlServer(connectionString, configureSqlRetry));

    services.AddResourceCache(configuration);
    services.AddSingleton(provider =>
    {
        var settings = provider.GetRequiredService<IOptions<InternalBlobStorageSettings>>().Value;
        return new BlobContainerClient(settings.ConnectionString, settings.BlobContainerName);
    });

    var kafkaConnection = configuration.GetRequiredSection(KafkaConstants.SectionName).Get<KafkaConnection>()!;
    RegisterKafka(services, kafkaConnection);

    services.AddSingleton<EvaluationEventProducer>();
    services.AddSingleton<EvaluationStatusPublisher>();
    services.AddSingleton<PatientPayloadStore>();
    services.AddSingleton<EvaluationMeasurement>();
    services.AddScoped<PatientEvaluationService>();

    // The host starts these in order, and waits for the measures before it starts the listener.
    services.AddSingleton<CompiledMeasureCache>();
    services.AddHostedService(provider => provider.GetRequiredService<CompiledMeasureCache>());
    services.AddHostedService<ResourcesNormalizedListener>();

    var kafkaHealthOptions = new KafkaHealthCheckConfiguration(kafkaConnection, MeasureEvalFirelySettings.ServiceName);
    services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck<MeasureEvalFirelyDbContext>>(HealthCheckNames.SqlServerDatabase)
            .AddCheck<ResourceCacheHealthCheck>(HealthCheckNames.ResourceCache)
            .AddKafka(kafkaHealthOptions.GetHealthCheckOptions(), HealthCheckType.Kafka.ToString())
            .AddKafkaListenersHealthCheck(configuration);

    services.AddLinkTelemetry(configuration, options =>
    {
        options.Environment = builder.Environment;
        options.ServiceName = MeasureEvalFirelySettings.ServiceName;
        options.ServiceVersion = version;
    });
}

static void RegisterKafka(IServiceCollection services, KafkaConnection connection)
{
    services.AddSingleton(connection);
    services.AddTransient<IKafkaConsumerFactory<string, ResourcesNormalizedValue>, KafkaConsumerFactory<string, ResourcesNormalizedValue>>();
    services.AddTransient<IKafkaProducerFactory<string, string>, KafkaProducerFactory<string, string>>();
    services.AddTransient<IKafkaProducerFactory<string, ResourcesNormalizedValue>, KafkaProducerFactory<string, ResourcesNormalizedValue>>();
    services.AddSingleton(typeof(IExceptionLogger<>), typeof(ExceptionLogger<>));
    services.AddSingleton(typeof(IDeadLetterExceptionHandler<,,>), typeof(DeadLetterExceptionHandler<,,>));

    services.RegisterKafkaProducer<string, DataAcquisitionRequestedValue>(connection, CreateProducerConfig());
    services.RegisterKafkaProducer<string, MeasureReportGeneratedValue>(connection, CreateProducerConfig());
    services.RegisterKafkaProducer<ReportStatusUpdatedKey, ReportStatusUpdatedValue>(connection, CreateProducerConfig());
}

// Murmur2Random is the Java client's partitioning, which MeasureEval uses for the same topics.
static ProducerConfig CreateProducerConfig()
{
    return new ProducerConfig { CompressionType = CompressionType.Zstd, Partitioner = Partitioner.Murmur2Random };
}

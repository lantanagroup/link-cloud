using System.Text;
using Confluent.Kafka;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Configuration;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.Listeners;
using LantanaGroup.Link.MeasureEvalFirely.Measurement;
using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.MeasureEvalFirely.Services;
using LantanaGroup.Link.MeasureEvalFirely.Tests.Messages;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.ResourceCache;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Workflow;

/// <summary>
/// The listener with the real workflow, database and blob storage. Kafka, the resource cache and Report are mocked.
/// </summary>
public sealed class WorkflowHarness : IDisposable
{
    public const string PayloadRoot = "http://azurite:10000/devstoreaccount1/internal/";
    public const string PatientId = "Patient-2bde0cec-001";

    private readonly ServiceProvider _services;

    public WorkflowHarness(WorkflowFixture fixture)
    {
        Cache.Setup(cache => cache.GetWithSourceAsync("correlation", It.IsAny<CancellationToken>()))
             .ReturnsAsync(() => new ResourceCacheRead(Cached, true));
        Cache.Setup(cache => cache.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
             .Callback(() => Cached = [])
             .Returns(Task.CompletedTask);
        Reports.Setup(client => client.GetScheduleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
               .ReturnsAsync((string id, CancellationToken _, bool _) => new LinkApiResponse<ReportScheduleApiModel>
               {
                   StatusCode = 200,
                   Body = new ReportScheduleApiModel { PayloadRootUri = $"{PayloadRoot}{FacilityId}/{id}" }
               });
        DeadLetters.SetupProperty(handler => handler.Topic);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped(_ => new MeasureEvalFirelyDbContext(fixture.DatabaseOptions));
        services.AddSingleton(fixture.Measures);
        services.AddSingleton(fixture.Container);
        services.AddSingleton(Cache.Object);
        services.AddSingleton(Reports.Object);
        services.AddSingleton(CreateProducer(DataRequests));
        services.AddSingleton(CreateProducer(GeneratedReports));
        services.AddSingleton(CreateProducer(StatusUpdates));
        services.AddSingleton<EvaluationEventProducer>();
        services.AddSingleton<EvaluationStatusPublisher>();
        services.AddSingleton<PatientPayloadStore>();
        services.AddSingleton<EvaluationMeasurement>();
        services.AddScoped<PatientEvaluationService>();
        _services = services.BuildServiceProvider();

        Listener = new ResourcesNormalizedListener(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ResourcesNormalizedListener>.Instance,
            Consumers.Object,
            DeadLetters.Object,
            _services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new MeasureEvalFirelySettings { MaxAttempts = 3, RetryDelay = TimeSpan.Zero }));
    }

    /// <summary>Its own for each test, because they share a database.</summary>
    public string FacilityId { get; } = $"facility-{Guid.NewGuid():N}";

    public ResourcesNormalizedListener Listener { get; }

    public List<DomainResource> Cached { get; set; } = [];

    public Mock<IKafkaConsumerFactory<string, ResourcesNormalizedValue>> Consumers { get; } = new();

    public Mock<IResourceCache> Cache { get; } = new();

    public Mock<IReportServiceClient> Reports { get; } = new();

    public Mock<IDeadLetterExceptionHandler<ResourcesNormalizedListener, string, ResourcesNormalizedValue>> DeadLetters { get; } = new();

    public List<Message<string, DataAcquisitionRequestedValue>> DataRequests { get; } = [];

    public List<Message<string, MeasureReportGeneratedValue>> GeneratedReports { get; } = [];

    public List<Message<ReportStatusUpdatedKey, ReportStatusUpdatedValue>> StatusUpdates { get; } = [];

    /// <summary>When set, sending a status update throws it.</summary>
    public Exception? StatusUpdateFailure { get; set; }

    public static List<DomainResource> ReadPatient(QueryType phase)
    {
        return ReferenceData.ReadInput($"{PatientId}.{phase.ToString().ToLowerInvariant()}.json").Cast<DomainResource>().ToList();
    }

    public ConsumeResult<string, ResourcesNormalizedValue> CreateMessage(QueryType phase, params string[] reportTrackingIds)
    {
        var headers = new Headers { { KafkaConstants.HeaderConstants.CorrelationId, Encoding.UTF8.GetBytes("correlation") } };
        KafkaHeaderHelper.SetMetricsMode(headers, "performance");
        return new ConsumeResult<string, ResourcesNormalizedValue>
        {
            Topic = "ResourcesNormalized",
            Partition = 1,
            Offset = 7,
            Message = new Message<string, ResourcesNormalizedValue>
            {
                Key = FacilityId,
                Headers = headers,
                Value = TestMessages.Create(phase, PatientId, reportTrackingIds)
            }
        };
    }

    public Task HandleAsync(ConsumeResult<string, ResourcesNormalizedValue> message)
    {
        return Listener.HandleAsync(message, CancellationToken.None);
    }

    /// <summary>
    /// Runs the initial phase and clears what it sent.
    /// </summary>
    public async Task CompleteInitialAsync(Action<ResourcesNormalizedValue>? change = null, params string[] reportTrackingIds)
    {
        Cached = ReadPatient(QueryType.Initial);
        var message = CreateMessage(QueryType.Initial, reportTrackingIds);
        change?.Invoke(message.Message.Value);
        await HandleAsync(message);
        Assert.Single(DataRequests);
        DataRequests.Clear();
        GeneratedReports.Clear();
        StatusUpdates.Clear();
        Cached = ReadPatient(QueryType.Supplemental);
    }

    public async Task<PatientEvaluationStatus?> ReadStatusAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MeasureEvalFirelyDbContext>().PatientEvaluationStatuses
                          .AsNoTracking()
                          .Include(status => status.Reports)
                          .SingleOrDefaultAsync(status => status.FacilityId == FacilityId);
    }

    public void VerifyCacheDeleted(Times times)
    {
        Cache.Verify(cache => cache.DeleteAsync(
                         It.Is<List<string>>(keys => keys.Single() == "correlation"), It.IsAny<CancellationToken>()), times);
    }

    public void VerifyDeadLettered(Times times)
    {
        DeadLetters.Verify(handler => handler.HandleExceptionAsync(
                               It.IsAny<ConsumeResult<string, ResourcesNormalizedValue>>(),
                               It.IsAny<DeadLetterException>(),
                               It.IsAny<string>(),
                               It.IsAny<CancellationToken>()), times);
    }

    public void Dispose()
    {
        _services.Dispose();
    }

    private IProducer<TKey, TValue> CreateProducer<TKey, TValue>(List<Message<TKey, TValue>> sent)
    {
        var producer = new Mock<IProducer<TKey, TValue>>();
        producer.Setup(p => p.ProduceAsync(It.IsAny<string>(), It.IsAny<Message<TKey, TValue>>(), It.IsAny<CancellationToken>()))
                .Returns((string _, Message<TKey, TValue> message, CancellationToken _) =>
                {
                    if (StatusUpdateFailure is not null && message.Value is ReportStatusUpdatedValue)
                    {
                        throw StatusUpdateFailure;
                    }

                    sent.Add(message);
                    return Task.FromResult(new DeliveryResult<TKey, TValue>());
                });
        return producer.Object;
    }
}

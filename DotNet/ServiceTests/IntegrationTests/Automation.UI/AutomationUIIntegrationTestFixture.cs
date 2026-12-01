using Automation.UI.Services;
using Link.LocalDev;
using Automation.UI.Services.Persistence;
using Automation.UI.Services.TestRail;
using Link.UI.Services;
using LantanaGroup.Automation.Generation;
using LantanaGroup.Link.Automation.Link.Configuration;
using LantanaGroup.Link.Automation.Link.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using Moq;
using Testcontainers.MongoDb;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.AutomationUI;

/// <summary>
/// Spins up a real MongoDB instance in a container so we can exercise the persistence
/// layer of <see cref="MongoSnapshotStore"/> and the startup migration in
/// <see cref="MongoIndexManager"/> end-to-end.
///
/// An in-memory fake would not surface the bugs this suite exists to protect against
/// � specifically the BSON canonical type-order rules that make a $gte filter against
/// an ISODate silently drop documents whose DateTimeOffset fields are still persisted
/// in the driver's default array-form representation.
/// </summary>
public sealed class AutomationUIIntegrationTestFixture : IAsyncLifetime, IDisposable
{
    // The same MongoDB image the local compose stack uses.
    private readonly MongoDbContainer _mongo = new MongoDbBuilder()
        .WithImage(DevStackImages.Mongo.Reference)
        .Build();

    private MongoClient? _client;
    private bool _disposed;

    public IMongoDatabase Database { get; private set; } = null!;

    /// <summary>Collection handle typed to the production document so tests and the
    /// store share identical class-map configuration.</summary>
    public IMongoCollection<AutomationRunDocument> RunsCollection =>
        Database.GetCollection<AutomationRunDocument>("automation_runs");

    /// <summary>Raw BSON handle for seeding legacy-shaped documents that bypass the
    /// typed serializer.</summary>
    public IMongoCollection<MongoDB.Bson.BsonDocument> RawRunsCollection =>
        Database.GetCollection<MongoDB.Bson.BsonDocument>("automation_runs");

    public IMongoCollection<MongoDB.Bson.BsonDocument> RawLogSequenceCollection =>
        Database.GetCollection<MongoDB.Bson.BsonDocument>("automation_log_sequences");

    public MongoSnapshotStore CreateStore() =>
        new(Database, NullLogger<MongoSnapshotStore>.Instance);

    public MongoFacilityTemplateStore CreateFacilityTemplateStore() =>
        new(Database);

    public MongoIndexManager CreateIndexManager() =>
        new(Database, NullLogger<MongoIndexManager>.Instance);

    /// <summary>
    /// Builds a real <see cref="AutomationRunManager"/> wired to the container-backed
    /// store so we can exercise <see cref="AutomationRunManager.GetDashboardStatsAsync"/>
    /// end-to-end. Dependencies that the dashboard path doesn't touch
    /// (SignalR hub, query-plan template store, host services) are mocked; the
    /// orchestrator is constructed without being started.
    /// </summary>
    public AutomationRunManager CreateRunManager(
        ITestRailPublisher? testRailPublisher = null,
        IMeasureTemplateStore? measureTemplateStore = null)
    {
        var store = CreateStore();
        var orchestrator = new RunSnapshotOrchestrator(
            store,
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<RunSnapshotOrchestrator>.Instance);
        var configuration = new ConfigurationBuilder().Build();
        var automation = new AutomationConfig();

        return new AutomationRunManager(
            CreateHub(),
            Options.Create(automation),
            NullLogger<AutomationRunManager>.Instance,
            new ServiceCollection().BuildServiceProvider(),
            configuration,
            orchestrator,
            store,
            Mock.Of<IQueryPlanTemplateStore>(),
            Mock.Of<INormalizationStore>(),
            Mock.Of<IOrganizationResourceMapTemplateStore>(),
            new ImportedBundleExecutionResolver(Database, Mock.Of<IImportedBundleContentStore>()),
            Mock.Of<IGeneratedPatientTemplateCache>(),
            new GeneratedTemplateCacheVersionStore(Database),
            Mock.Of<ILivePatientEventInjector>(),
            Mock.Of<IPatientConfigurationStore>(),
            measureTemplateStore ?? Mock.Of<IMeasureTemplateStore>(),
            Mock.Of<IFacilityTemplateStore>(),
            testRailPublisher ?? new NoOpTestRailPublisher(),
            Options.Create(new FacilityIdFormatSettings()),
            new EhrSystemCatalog(configuration, new FixedAutomationOptions(automation)));
    }

    private sealed class FixedAutomationOptions(AutomationConfig value) : IOptionsMonitor<AutomationConfig>
    {
        public AutomationConfig CurrentValue { get; } = value;
        public AutomationConfig Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<AutomationConfig, string?> listener) => null;
    }

    private static IHubContext<RunHub> CreateHub()
    {
        var proxy = new Mock<IClientProxy>();
        proxy.Setup(p => p.SendCoreAsync(
                It.IsAny<string>(),
                It.IsAny<object?[]>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);
        var hub = new Mock<IHubContext<RunHub>>();
        hub.SetupGet(h => h.Clients).Returns(clients.Object);
        return hub.Object;
    }

    public async Task InitializeAsync()
    {
        await _mongo.StartAsync();
        _client = new MongoClient(_mongo.GetConnectionString());
        // Each fixture instance uses a unique DB to keep parallel collections (if any)
        // from colliding. xUnit serializes tests within the IntegrationTests collection,
        // but being defensive costs nothing here.
        Database = _client.GetDatabase($"automation_ui_tests_{Guid.NewGuid():N}");
    }

    /// <summary>Drops the automation_runs collection so each test starts from a known
    /// empty state without restarting the container.</summary>
    public async Task ResetAsync()
    {
        await DropCollectionIfExistsAsync("automation_runs");
        await DropCollectionIfExistsAsync("automation_run_inputs");
        await DropCollectionIfExistsAsync("automation_snapshots");
        await DropCollectionIfExistsAsync("automation_logs");
        await DropCollectionIfExistsAsync("automation_log_sequences");
        await DropCollectionIfExistsAsync(MongoFacilityTemplateStore.CollectionName);
    }

    private async Task DropCollectionIfExistsAsync(string collectionName)
    {
        try
        {
            await Database.DropCollectionAsync(collectionName);
        }
        catch (MongoCommandException ex) when (ex.CodeName == "NamespaceNotFound")
        {
            // already absent
        }
    }

    public async Task DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            await _mongo.DisposeAsync();
        }
        catch
        {
            // best effort on teardown
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        DisposeAsync().GetAwaiter().GetResult();
    }
}

internal sealed class NoOpTestRailPublisher : ITestRailPublisher
{
    public System.Threading.Tasks.Task<IReadOnlyList<TestRailRunReference>> PublishScenarioRunAsync(
        ScenarioTestRailPublishRequest request, CancellationToken cancellationToken = default)
        => System.Threading.Tasks.Task.FromResult<IReadOnlyList<TestRailRunReference>>([]);

    public System.Threading.Tasks.Task<IReadOnlyList<TestRailRunReference>> PublishApiHealthRunAsync(
        ApiHealthTestRailPublishRequest request, CancellationToken cancellationToken = default)
        => System.Threading.Tasks.Task.FromResult<IReadOnlyList<TestRailRunReference>>([]);
}

internal sealed class RecordingTestRailPublisher : ITestRailPublisher
{
    private readonly List<ScenarioTestRailPublishRequest> _scenarios = [];
    private readonly List<ApiHealthTestRailPublishRequest> _apiHealth = [];

    public IReadOnlyList<ScenarioTestRailPublishRequest> ScenarioCalls => _scenarios;
    public IReadOnlyList<ApiHealthTestRailPublishRequest> ApiHealthCalls => _apiHealth;

    public System.Threading.Tasks.Task<IReadOnlyList<TestRailRunReference>> PublishScenarioRunAsync(
        ScenarioTestRailPublishRequest request, CancellationToken cancellationToken = default)
    {
        _scenarios.Add(request);
        return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TestRailRunReference>>([]);
    }

    public System.Threading.Tasks.Task<IReadOnlyList<TestRailRunReference>> PublishApiHealthRunAsync(
        ApiHealthTestRailPublishRequest request, CancellationToken cancellationToken = default)
    {
        _apiHealth.Add(request);
        return System.Threading.Tasks.Task.FromResult<IReadOnlyList<TestRailRunReference>>([]);
    }
}

using Azure.Storage.Blobs;
using LantanaGroup.Link.MeasureEvalFirely.Data;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.MeasureEvalFirely.Tests.Data;
using Link.LocalDev;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.Azurite;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Workflow;

/// <summary>
/// A database with the imported measure, the service's compiled measures, and a blob container.
/// </summary>
public sealed class WorkflowFixture : IAsyncLifetime
{
    private readonly SqlServerFixture _sqlServer = new();
    private readonly AzuriteContainer _azurite = new AzuriteBuilder(DevStackImages.Azurite.Reference)
                                                 .WithCommand("--skipApiVersionCheck").Build();
    private ServiceProvider? _services;

    public DbContextOptions<MeasureEvalFirelyDbContext> DatabaseOptions { get; private set; } = null!;

    public CompiledMeasureCache Measures { get; private set; } = null!;

    public BlobContainerClient Container { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_sqlServer.InitializeAsync(), _azurite.StartAsync());

        Container = new BlobContainerClient(_azurite.GetConnectionString(), "internal");
        await Container.CreateAsync();

        DatabaseOptions = _sqlServer.CreateOptions("workflow");
        await using var database = await _sqlServer.CreateDatabaseAsync("workflow");
        _services = new ServiceCollection().AddScoped(_ => new MeasureEvalFirelyDbContext(DatabaseOptions)).BuildServiceProvider();
        Measures = new CompiledMeasureCache(_services.GetRequiredService<IServiceScopeFactory>(), NullLoggerFactory.Instance);

        // A service without measures must not start and then fail every patient.
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Measures.StartAsync(CancellationToken.None));
        Assert.Contains("MeasureImport", exception.Message);

        database.MeasureDefinitions.Add(ReferenceData.ReadMeasure());
        await database.SaveChangesAsync();
        await Measures.StartAsync(CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        Measures?.Dispose();
        await Task.WhenAll(_sqlServer.DisposeAsync(), _azurite.DisposeAsync().AsTask());
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }
    }
}

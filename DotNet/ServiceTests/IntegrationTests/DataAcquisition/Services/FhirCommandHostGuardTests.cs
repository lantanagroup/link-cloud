using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi.Commands;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Medallion.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Services;

/// <summary>
/// The commands that acquire a facility's data, against a real local FHIR stand-in.
/// </summary>
[Trait("Category", "IntegrationTests")]
public class FhirCommandHostGuardTests : IAsyncLifetime
{
    private const string PatientJson = """{"resourceType":"Patient","id":"p1"}""";
    private const string BundleJson = """{"resourceType":"Bundle","type":"searchset","entry":[]}""";

    private readonly List<string> _requestedPaths = [];
    private WebApplication _server = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        _server = builder.Build();
        _server.Run(async context =>
        {
            _requestedPaths.Add(context.Request.Path);

            if (context.Request.Path == "/redirect/Patient/p1")
            {
                context.Response.Redirect("/Patient/p1");
                return;
            }

            context.Response.ContentType = "application/fhir+json";
            await context.Response.WriteAsync(context.Request.Path.StartsWithSegments("/Patient/p1") ? PatientJson : BundleJson);
        });

        await _server.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Read_InternalHost_IsRefusedBeforeAnyRequest()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(allowInternalAddresses: false, BaseUrl));

        Assert.Empty(_requestedPaths);
    }

    [Fact]
    public async Task Read_InternalAddressesAllowed_ReachesTheServer()
    {
        var resource = await ReadAsync(allowInternalAddresses: true, BaseUrl);

        Assert.Equal("p1", resource.Id);
        Assert.Equal(["/Patient/p1"], _requestedPaths);
    }

    [Fact]
    public async Task Read_ServerRedirects_DoesNotFollow()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => ReadAsync(allowInternalAddresses: true, $"{BaseUrl}/redirect"));

        Assert.Equal(["/redirect/Patient/p1"], _requestedPaths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_InternalHost_IsRefusedBeforeAnyRequest(bool nonPaging)
    {
        var sut = new SearchFhirCommand(NullLogger<SearchFhirCommand>.Instance,
                                        new HttpClient(),
                                        Mock.Of<IDataAcquisitionServiceMetrics>(),
                                        CreateSemaphoreProvider(),
                                        Options.Create(new DistributedLockSettings()),
                                        Mock.Of<IAuthenticationRetrievalService>(),
                                        Mock.Of<IOptionsMonitor<TelemetrySettings>>(m => m.CurrentValue == new TelemetrySettings()),
                                        CreateGuard(allowInternalAddresses: false));
        var request = new SearchFhirCommandRequest(CreateQueryConfiguration(BaseUrl), ResourceType.Patient, new SearchParams(),
                                                   "facility", null, null, null, FhirQueryType.Search, null);

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            if (nonPaging)
            {
                await sut.ExecuteNonPagingAsync(request, CancellationToken.None);
                return;
            }

            await foreach (var _ in sut.ExecuteAsync(request))
            {
            }
        });

        Assert.Empty(_requestedPaths);
    }

    private string BaseUrl => _server.Urls.First();

    private static async Task<DomainResource> ReadAsync(bool allowInternalAddresses, string baseUrl)
    {
        var sut = new ReadFhirCommand(NullLogger<ReadFhirCommand>.Instance,
                                      new HttpClient(),
                                      CreateSemaphoreProvider(),
                                      Options.Create(new DistributedLockSettings()),
                                      Mock.Of<IAuthenticationRetrievalService>(),
                                      CreateGuard(allowInternalAddresses));

        return await sut.ExecuteAsync(new ReadFhirCommandRequest("facility",
                                                                  ResourceType.Patient,
                                                                  "p1",
                                                                  baseUrl,
                                                                  CreateQueryConfiguration(baseUrl),
                                                                  null));
    }

    private static FacilityHostGuard CreateGuard(bool allowInternalAddresses)
    {
        return new FacilityHostGuard(Options.Create(new FacilityConnectionSettings
        {
            AllowInternalAddresses = allowInternalAddresses
        }));
    }

    private static FhirQueryConfigurationModel CreateQueryConfiguration(string baseUrl) => new()
    {
        FhirServerBaseUrl = baseUrl,
        MaxConcurrentRequests = 1
    };

    private static IDistributedSemaphoreProvider CreateSemaphoreProvider()
    {
        var semaphore = new Mock<IDistributedSemaphore>();
        semaphore
            .Setup(s => s.AcquireAsync(It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns(() => new ValueTask<IDistributedSynchronizationHandle>(Mock.Of<IDistributedSynchronizationHandle>()));

        var provider = new Mock<IDistributedSemaphoreProvider>();
        provider
            .Setup(p => p.CreateSemaphore(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(semaphore.Object);

        return provider.Object;
    }
}

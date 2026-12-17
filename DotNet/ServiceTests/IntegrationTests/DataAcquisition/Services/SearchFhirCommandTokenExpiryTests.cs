using System.Collections.Concurrent;
using DataAcquisition.Domain.Application.Models;
using Hl7.Fhir.Model;
using Hl7.Fhir.Rest;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Interfaces;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.Auth;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services.FhirApi.Commands;
using LantanaGroup.Link.Shared.Application.Extensions.Caching;
using LantanaGroup.Link.Shared.Application.Interfaces.Services;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Telemetry;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Medallion.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using UnitTests.DataAcquisition.Auth;
using FhirQueryType = LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition.FhirQueryType;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Services;

/// <summary>
/// A paged search against a local server whose access tokens expire before the last page is read.
/// </summary>
[Trait("Category", "IntegrationTests")]
public class SearchFhirCommandTokenExpiryTests : IAsyncLifetime
{
    private const int TokenLifetimeSeconds = 3;
    private const int PageCount = 6;
    private static readonly TimeSpan PageDelay = TimeSpan.FromMilliseconds(800);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokenExpirations = new();
    private int _refusedRequests;
    private WebApplication _server = null!;

    private string BaseUrl => _server.Urls.First();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        _server = builder.Build();
        _server.Run(HandleAsync);

        await _server.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task ExecuteAsync_SearchOutlivesItsToken_ReadsEveryPageWithAValidToken()
    {
        var pages = 0;

        await foreach (var _ in CreateCommand().ExecuteAsync(CreateRequest()))
        {
            pages++;
        }

        Assert.Equal(PageCount, pages);
        Assert.Equal(0, _refusedRequests);
        Assert.True(_tokenExpirations.Count >= 2, "The search finished before its first token expired.");
    }

    private async Task HandleAsync(HttpContext context)
    {
        if (context.Request.Path == "/token")
        {
            var token = Guid.NewGuid().ToString("N");
            _tokenExpirations[token] = DateTimeOffset.UtcNow.AddSeconds(TokenLifetimeSeconds);
            await context.Response.WriteAsJsonAsync(new { access_token = token, expires_in = TokenLifetimeSeconds },
                                                    context.RequestAborted);
            return;
        }

        if (!HasValidToken(context.Request))
        {
            Interlocked.Increment(ref _refusedRequests);
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await Task.Delay(PageDelay, context.RequestAborted);

        var page = int.TryParse(context.Request.Query["page"], out var requested) ? requested : 1;
        var links = page < PageCount
            ? $$"""[{"relation":"next","url":"{{BaseUrl}}/Patient?page={{page + 1}}"}]"""
            : "[]";
        context.Response.ContentType = "application/fhir+json";
        await context.Response.WriteAsync(
            $$"""{"resourceType":"Bundle","type":"searchset","link":{{links}},"entry":[]}""",
            context.RequestAborted);
    }

    private bool HasValidToken(HttpRequest request)
    {
        var token = request.Headers.Authorization.ToString().Replace("Bearer ", "");
        return _tokenExpirations.TryGetValue(token, out var expiresAt) && DateTimeOffset.UtcNow < expiresAt;
    }

    private SearchFhirCommand CreateCommand()
    {
        var secretManager = new Mock<ISecretManager>();
        secretManager
            .Setup(s => s.GetSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("secret");

        var tokenCache = new FacilityAccessTokenCache(new InMemoryCacheService(new MemoryCache(new MemoryCacheOptions())),
                                                      TokenLockProviders.Granting(),
                                                      NullLogger<FacilityAccessTokenCache>.Instance);
        var oauth = new OAuth(new HttpClient(), NullLogger<OAuth>.Instance, tokenCache, secretManager.Object);

        var retrieval = new Mock<IAuthenticationRetrievalService>();
        retrieval
            .Setup(r => r.GetAuthenticationService(It.IsAny<AuthenticationConfigurationModel>()))
            .Returns(oauth);

        return new SearchFhirCommand(NullLogger<SearchFhirCommand>.Instance,
                                     new HttpClient(),
                                     Mock.Of<IDataAcquisitionServiceMetrics>(),
                                     CreateSemaphoreProvider(),
                                     Options.Create(new DistributedLockSettings()),
                                     retrieval.Object,
                                     Mock.Of<IOptionsMonitor<TelemetrySettings>>(m => m.CurrentValue == new TelemetrySettings()),
                                     new FacilityHostGuard(Options.Create(new FacilityConnectionSettings
                                     {
                                         AllowInternalAddresses = true
                                     })));
    }

    private SearchFhirCommandRequest CreateRequest()
    {
        var queryConfiguration = new FhirQueryConfigurationModel
        {
            FhirServerBaseUrl = BaseUrl,
            MaxConcurrentRequests = 1,
            Authentication = new AuthenticationConfigurationModel
            {
                AuthType = "OAuth",
                TokenUrl = $"{BaseUrl}/token",
                ClientId = "client-id",
                ClientSecret = "client-secret"
            }
        };

        return new SearchFhirCommandRequest(queryConfiguration, ResourceType.Patient, new SearchParams(), "facility",
                                            null, null, null, FhirQueryType.Search, null);
    }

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

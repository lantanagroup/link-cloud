using LantanaGroup.Link.DataAcquisition.Domain.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Net;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Services;

/// <summary>
/// The connection test's HTTP client as the service registers it, against a real local server.
/// </summary>
[Trait("Category", "IntegrationTests")]
public class FhirHttpClientTests : IAsyncLifetime
{
    private readonly List<string> _requestedPaths = [];
    private WebApplication _server = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        _server = builder.Build();
        _server.Run(context =>
        {
            _requestedPaths.Add(context.Request.Path);

            if (context.Request.Path == "/redirect/metadata")
            {
                context.Response.Redirect("/metadata");
            }

            return Task.CompletedTask;
        });

        await _server.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task GetAsync_InternalHost_IsRefusedBeforeAnyRequest()
    {
        using var services = BuildServices();

        await Assert.ThrowsAsync<HttpRequestException>(() => CreateClient(services).GetAsync($"{BaseUrl}/metadata"));

        Assert.Empty(_requestedPaths);
    }

    [Fact]
    public async Task GetAsync_InternalAddressesAllowed_ReachesTheServer()
    {
        using var services = BuildServices(allowInternalAddresses: true);

        using var response = await CreateClient(services).GetAsync($"{BaseUrl}/metadata");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["/metadata"], _requestedPaths);
    }

    [Fact]
    public async Task GetAsync_ServerRedirects_DoesNotFollow()
    {
        using var services = BuildServices(allowInternalAddresses: true);

        using var response = await CreateClient(services).GetAsync($"{BaseUrl}/redirect/metadata");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(["/redirect/metadata"], _requestedPaths);
    }

    [Fact]
    public void Handler_DoesNotUseAProxy()
    {
        using var services = BuildServices();

        var handler = services.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler("FhirHttpClient");
        while (handler is DelegatingHandler delegatingHandler)
        {
            handler = delegatingHandler.InnerHandler!;
        }

        Assert.False(Assert.IsType<SocketsHttpHandler>(handler).UseProxy);
    }

    private string BaseUrl => _server.Urls.First();

    private static HttpClient CreateClient(IServiceProvider services) =>
        services.GetRequiredService<IHttpClientFactory>().CreateClient("FhirHttpClient");

    private static ServiceProvider BuildServices(bool? allowInternalAddresses = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FacilityConnection:AllowInternalAddresses"] = allowInternalAddresses?.ToString()
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.RegisterHittpClient(configuration);

        return services.BuildServiceProvider();
    }
}

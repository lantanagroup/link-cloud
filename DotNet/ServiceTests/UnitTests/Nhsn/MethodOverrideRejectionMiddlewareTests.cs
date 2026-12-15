using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Http;
using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Text.Json.Nodes;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Nhsn;

[Trait("Category", "UnitTests")]
public class MethodOverrideRejectionMiddlewareTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private int _handledRequests;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetailsService(options =>
        {
            options.Environment = builder.Environment;
            options.ServiceName = "NHSN-App-BFF";
        });

        _app = builder.Build();
        // Same order as the BFF's Program.SetupMiddleware.
        _app.UseExceptionHandler();
        _app.UseStatusCodePages();
        _app.UseMiddleware<MethodOverrideRejectionMiddleware>();
        _app.UseRouting();
        _app.MapGet("/lookup", Handle);
        _app.MapDelete("/lookup", Handle);

        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _app.DisposeAsync();
    }

    [Theory]
    [InlineData("X-HTTP-Method", "DELETE")]
    [InlineData("X-HTTP-Method-Override", "DELETE")]
    [InlineData("X-Method-Override", "DELETE")]
    [InlineData("x-http-method-override", "delete")]
    [InlineData("X-HTTP-Method-Override", "GET")]
    [InlineData("X-HTTP-Method-Override", "NOT-A-METHOD")]
    public async Task InvokeAsync_OverrideHeader_ReturnsBadRequest(string header, string value)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/lookup");
        request.Headers.Add(header, value);

        await AssertRefusedAsync(request);
    }

    [Theory]
    [InlineData("/lookup?_method=DELETE")]
    [InlineData("/lookup?code=1&X-HTTP-Method-Override=DELETE")]
    public async Task InvokeAsync_OverrideQueryParameter_ReturnsBadRequest(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        await AssertRefusedAsync(request);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task InvokeAsync_NoOverride_ReachesTheEndpoint(string method)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), "/lookup?method=value");

        using var response = await _app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _handledRequests);
    }

    private IResult Handle()
    {
        _handledRequests++;
        return Results.Ok();
    }

    private async Task AssertRefusedAsync(HttpRequestMessage request)
    {
        using var response = await _app.GetTestClient().SendAsync(request);
        var problem = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("HTTP method override is not supported.", problem["detail"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(problem["traceId"]?.GetValue<string>()));
        Assert.Equal(0, _handledRequests);
    }
}

using System.Net;
using System.Net.Http.Json;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Submission.Application.Middleware;
using LantanaGroup.Link.Submission.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Submission;

[Trait("Category", "UnitTests")]
public class ConditionalEndpointTests
{
    [Theory]
    [InlineData("/api/submission/facility/report")]
    [InlineData("/api/submission/entries/44444444-4444-4444-4444-444444444444/files")]
    public async Task DisabledDownload_ReturnsNotFoundProblemDetails(string path)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["Features:DownloadReportEnabled"] = "false";
        builder.Services.AddControllers()
            .ConfigureApplicationPartManager(manager => manager.ApplicationParts.Clear())
            .AddApplicationPart(typeof(SubmissionController).Assembly);
        builder.Services.AddApiProblemDetails();

        await using var app = builder.Build();
        app.UseApiProblemDetails();
        app.UseRouting();
        app.UseMiddleware<ConditionalEndpoint>();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();

        using var client = app.GetTestClient();
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(404, problem.Status);
        Assert.Equal("This feature is disabled.", problem.Detail);
        Assert.False(string.IsNullOrWhiteSpace(problem.Extensions["traceId"]?.ToString()));
    }
}

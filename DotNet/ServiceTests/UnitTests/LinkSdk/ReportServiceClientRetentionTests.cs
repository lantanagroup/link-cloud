using System.Text.Json;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.LinkSdk;

/// <summary>
/// Covers the SDK's retention operations: the route and verb of each, and what it makes of the answer.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportServiceClientRetentionTests
{
    [Theory]
    [InlineData("P90D")]
    [InlineData(null)]
    public async Task StartRetentionRunAsync_Window_IsPostedInTheBody(string? window)
    {
        var runId = Guid.NewGuid();
        using var http = new FakeHttpBoundary(
            $$"""{"runId":"{{runId}}","window":"P90D","cleanupCount":2,"reportCount":30,"skippedReportCount":1}""",
            201);
        using var client = CreateClient(http);

        var result = await client.StartRetentionRunAsync(window);

        var request = http.SingleRequest();
        Assert.Equal("POST", request.Method);
        Assert.Equal("/api/report/retention-runs", request.Path);
        Assert.Equal(window, JsonDocument.Parse(request.Body).RootElement.GetProperty("window").GetString());
        Assert.Equal(201, result.StatusCode);
        Assert.Equal(runId, result.Body!.RunId);
        Assert.Equal(30, result.Body.ReportCount);
    }

    [Fact]
    public async Task StartRetentionRunAsync_AnotherRunIsActive_ReturnsTheProblem()
    {
        using var http = new FakeHttpBoundary("""{"title":"Conflict","status":409,"activeRunId":"run-1"}""", 409);
        using var client = CreateClient(http);

        var result = await client.StartRetentionRunAsync();

        Assert.Equal(409, result.StatusCode);
        Assert.Null(result.Body);
        Assert.Contains("run-1", result.RawBody);
    }

    [Fact]
    public async Task GetRetentionRunsAsync_Page_IsSentInTheQuery()
    {
        using var http = new FakeHttpBoundary(
            """{"records":[{"status":"Partial","initiatedBy":"Manual"}],"metadata":{"totalCount":21}}""");
        using var client = CreateClient(http);

        var result = await client.GetRetentionRunsAsync(20, 2);

        var request = http.SingleRequest();
        Assert.Equal("GET", request.Method);
        Assert.Equal("/api/report/retention-runs", request.Path);
        Assert.Equal("?pageSize=20&pageNumber=2", request.Query);
        Assert.Equal(21, result.Body!.Metadata.TotalCount);
        Assert.Equal(RetentionCleanupStatus.Partial, Assert.Single(result.Body.Records).Status);
    }

    [Fact]
    public async Task GetRetentionRunAsync_RunId_IsInThePath()
    {
        var runId = Guid.NewGuid();
        using var http = new FakeHttpBoundary($$"""{"runId":"{{runId}}","cleanups":[{"reportCount":3}]}""");
        using var client = CreateClient(http);

        var result = await client.GetRetentionRunAsync(runId);

        var request = http.SingleRequest();
        Assert.Equal("GET", request.Method);
        Assert.Equal($"/api/report/retention-runs/{runId}", request.Path);
        Assert.Equal(3, Assert.Single(result.Body!.Cleanups).ReportCount);
    }

    [Fact]
    public async Task GetRetentionSettingsAsync_Always_ReturnsTheWindowAndLimits()
    {
        using var http = new FakeHttpBoundary("""{"window":"P3M","maxMonths":36,"maxDays":1095}""");
        using var client = CreateClient(http);

        var result = await client.GetRetentionSettingsAsync();

        var request = http.SingleRequest();
        Assert.Equal("GET", request.Method);
        Assert.Equal("/api/report/retention-settings", request.Path);
        Assert.Equal("P3M", result.Body!.Window);
        Assert.Equal(36, result.Body.MaxMonths);
        Assert.Equal(1095, result.Body.MaxDays);
    }

    private static ReportServiceClient CreateClient(FakeHttpBoundary http)
    {
        return new ReportServiceClient(
            Options.Create(new ServiceRegistry { ReportServiceUrl = http.BaseUrl }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions
            {
                AllowAnonymous = true
            }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
            new Mock<ICreateSystemToken>().Object);
    }
}

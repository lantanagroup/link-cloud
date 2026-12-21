using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Controllers;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Calls the retention endpoints over HTTP, for what a direct call to the actions cannot show: the routes, a
/// request with no body, the length limit, and the JSON a client reads.
/// </summary>
[Trait("Category", "UnitTests")]
public class RetentionRunControllerHttpTests
{
    private static readonly RetentionRunRequest Run = new()
    {
        RunId = Guid.NewGuid(),
        Window = new RetentionWindow { Unit = RetentionWindowUnit.Months, Count = 3 },
        CutoffDateTime = new DateTimeOffset(2026, 9, 18, 0, 0, 0, TimeSpan.Zero),
        InitiatedBy = RetentionInitiatedBy.Manual,
        InitiatedByUserId = "user-1",
        InitiatedByUserName = "Pat Admin"
    };

    private readonly Mock<IManualRetentionRun> _manualRun = new();
    private readonly Mock<IRetentionRunQuery> _query = new();

    [Fact]
    public async Task Post_NoBody_StartsARunWithTheConfiguredWindow()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Started,
            Run = Run,
            Outcome = new RetentionRunOutcome(1, 2, 0)
        });
        using var host = await StartAsync();

        using var response = await host.GetTestClient().PostAsync("/api/report/retention-runs", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/report/retention-runs/{Run.RunId}", response.Headers.Location!.OriginalString);
        _manualRun.Verify(m => m.RequestAsync(null, "Unknown", "Unknown", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Post_BearerToken_NeedsNoAntiforgeryToken()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Started,
            Run = Run,
            Outcome = new RetentionRunOutcome(1, 2, 0)
        });
        using var host = await StartAsync(anonymousAccess: false);
        var client = host.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "token");

        using var response = await client.PostAsync("/api/report/retention-runs", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Post_NoBearerOrAntiforgeryToken_IsRejected()
    {
        using var host = await StartAsync(anonymousAccess: false);

        using var response = await host.GetTestClient().PostAsync("/api/report/retention-runs", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        _manualRun.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Post_Window_IsReadFromTheBody()
    {
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.NothingEligible,
            Run = Run,
            Outcome = new RetentionRunOutcome(0, 0, 0)
        });
        using var host = await StartAsync();

        using var response = await PostAsync(host, """{"window":"P1D"}""");
        using var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("runId").ValueKind);
        Assert.Equal(0, body.RootElement.GetProperty("reportCount").GetInt32());
        _manualRun.Verify(m => m.RequestAsync(
                              It.Is<RetentionWindow?>(w => w!.Unit == RetentionWindowUnit.Days && w.Count == 1),
                              It.IsAny<string>(),
                              It.IsAny<string>(),
                              It.IsAny<CancellationToken>()),
                          Times.Once);
    }

    [Theory]
    [InlineData("""{"window":"P99Y"}""")]
    [InlineData("""{"window":"P3M and much more text than a window needs"}""")]
    [InlineData("""{"window":3}""")]
    public async Task Post_InvalidWindow_ReturnsBadRequest(string json)
    {
        using var host = await StartAsync();

        using var response = await PostAsync(host, json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        _manualRun.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Post_AnotherRunIsActive_ReturnsAProblemNamingIt()
    {
        var active = new ActiveRetentionRun(Guid.NewGuid(), new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        SetupResult(new ManualRetentionRunResult
        {
            Status = ManualRetentionRunStatus.Refused,
            ActiveRun = active
        });
        using var host = await StartAsync();

        using var response = await PostAsync(host, "{}");
        using var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(active.RunId, body.RootElement.GetProperty("activeRunId").GetGuid());
        Assert.Equal(active.StartedDateTime,
                     body.RootElement.GetProperty("activeRunStartedDateTime").GetDateTimeOffset());
    }

    [Fact]
    public async Task Get_Runs_ReturnsRecordsAndMetadataWithEnumNames()
    {
        var page = new PagedConfigModel<RetentionRunModel>(
            [
                new RetentionRunModel
                {
                    RunId = Run.RunId,
                    InitiatedBy = RetentionInitiatedBy.Manual,
                    InitiatedByUserName = "Pat Admin",
                    Window = "P3M",
                    CutoffDateTime = Run.CutoffDateTime,
                    Status = RetentionCleanupStatus.InProgress,
                    IsActive = true,
                    StartedDateTime = Run.CutoffDateTime.AddMonths(3),
                    ReportCount = 2
                }
            ],
            new PaginationMetadata(5, 2, 6));
        _query
            .Setup(q => q.SearchAsync(5, 2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(page);
        using var host = await StartAsync();

        using var response = await host.GetTestClient().GetAsync("/api/report/retention-runs?pageSize=5&pageNumber=2");
        using var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var record = Assert.Single(body.RootElement.GetProperty("records").EnumerateArray());
        Assert.Equal("InProgress", record.GetProperty("status").GetString());
        Assert.Equal("Manual", record.GetProperty("initiatedBy").GetString());
        Assert.False(record.TryGetProperty("initiatedByUserId", out _));
        Assert.Equal(6, body.RootElement.GetProperty("metadata").GetProperty("totalCount").GetInt64());
    }

    [Fact]
    public async Task Get_Settings_ReturnsTheWindow()
    {
        using var host = await StartAsync();

        using var response = await host.GetTestClient().GetAsync("/api/report/retention-settings");
        using var body = await ReadAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("P3M", body.RootElement.GetProperty("window").GetString());
    }

    private static Task<HttpResponseMessage> PostAsync(IHost host, string json)
    {
        return host.GetTestClient().PostAsync("/api/report/retention-runs",
                                              new StringContent(json, Encoding.UTF8, "application/json"));
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    private void SetupResult(ManualRetentionRunResult result)
    {
        _manualRun
            .Setup(m => m.RequestAsync(It.IsAny<RetentionWindow?>(),
                                       It.IsAny<string>(),
                                       It.IsAny<string>(),
                                       It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
    }

    // The policy always succeeds, so that only the antiforgery check can reject a request.
    private Task<IHost> StartAsync(bool anonymousAccess = true)
    {
        return new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Authentication:EnableAnonymousAccess"] = anonymousAccess.ToString()
                }))
            .ConfigureWebHost(webHost => webHost
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddSingleton(_manualRun.Object);
                    services.AddSingleton(_query.Object);
                    services.AddSingleton(RetentionCheckSettings.FromConfiguration(
                        new ConfigurationBuilder().Build()));
                    services.AddAntiforgery();
                    services.AddAuthorizationBuilder()
                        .AddPolicy(PolicyNames.IsLinkAdmin, policy => policy.RequireAssertion(_ => true));
                    services.AddControllers()
                        .AddApplicationPart(typeof(RetentionRunController).Assembly);
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseAuthorization();
                    app.UseEndpoints(endpoints => endpoints.MapControllers());
                }))
            .StartAsync();
    }
}

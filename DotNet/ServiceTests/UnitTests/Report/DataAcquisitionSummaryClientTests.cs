using System.Net;
using System.Text;
using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class DataAcquisitionSummaryClientTests
{
    private static readonly Guid ScheduleId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    [Fact]
    public async Task GetReportSummary_RoundTripsDatesAndCount()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {
              "totalResourcesAcquired": 12,
              "earliestExecutionDate": "2025-01-02T03:04:05Z",
              "latestExecutionDate": "2025-01-09T10:11:12Z"
            }
            """);
        var created = new List<HttpClient>();
        var client = Client(handler, allowAnonymous: true, created: created);

        var summary = await client.GetReportSummaryAsync(ScheduleId, CancellationToken.None);

        Assert.Equal(
            new Uri($"http://da.test/api/data-acquisition/acquisition-logs/report/{ScheduleId:D}/summary"),
            handler.Request!.RequestUri);
        Assert.Equal(TimeSpan.FromSeconds(100), created.Single().Timeout);
        Assert.Null(handler.Request.Headers.Authorization);
        Assert.Equal(12, summary.TotalResourcesAcquired);
        Assert.Equal(new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc), summary.EarliestExecutionDate);
        Assert.Equal(new DateTime(2025, 1, 9, 10, 11, 12, DateTimeKind.Utc), summary.LatestExecutionDate);
    }

    [Fact]
    public async Task GetReportSummary_OmittedDates_AreNullAndCountDefaultsToZero()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{ "reportId": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee" }""");
        var client = Client(handler, allowAnonymous: true);

        var summary = await client.GetReportSummaryAsync(ScheduleId, CancellationToken.None);

        Assert.Null(summary.EarliestExecutionDate);
        Assert.Null(summary.LatestExecutionDate);
        Assert.Equal(0, summary.TotalResourcesAcquired);
    }

    [Fact]
    public async Task GetReportSummary_WhenNotAnonymous_SendsSystemToken()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{ "totalResourcesAcquired": 1 }""");
        var tokens = new Mock<ICreateSystemToken>();
        tokens.Setup(t => t.ExecuteAsync("signing-key", 2)).ReturnsAsync("system-token");
        var client = Client(handler, allowAnonymous: false, signingKey: "signing-key", tokens: tokens.Object);

        await client.GetReportSummaryAsync(ScheduleId, CancellationToken.None);

        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        Assert.Equal("system-token", handler.Request.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task GetReportSummary_NonSuccess_ThrowsWithoutUrlOrBody()
    {
        const string body = "upstream at secret-host.example failed";
        var handler = new StubHandler(HttpStatusCode.ServiceUnavailable, body);
        var client = Client(handler, allowAnonymous: true);

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetReportSummaryAsync(ScheduleId, CancellationToken.None));

        Assert.Contains(ScheduleId.ToString("D"), ex.Message);
        Assert.Contains("503", ex.Message);
        Assert.DoesNotContain("da.test", ex.Message);
        Assert.DoesNotContain("secret-host.example", ex.Message);
        Assert.DoesNotContain(body, ex.Message);
    }

    [Fact]
    public async Task GetReportSummary_MissingUrl_ThrowsBeforeCalling()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var client = Client(handler, allowAnonymous: true, serviceUrl: "");

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetReportSummaryAsync(ScheduleId, CancellationToken.None));

        Assert.Null(handler.Request);
        Assert.DoesNotContain("http", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetReportSummary_MissingSigningKey_ThrowsBeforeCalling()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var client = Client(handler, allowAnonymous: false, signingKey: null);

        await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetReportSummaryAsync(ScheduleId, CancellationToken.None));

        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task GetReportSummary_CallerCancelled_Rethrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var client = Client(handler, allowAnonymous: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetReportSummaryAsync(ScheduleId, cts.Token));
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task GetReportSummary_TimeoutWithoutCallerCancellation_Wraps()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}")
        {
            Throw = new TaskCanceledException("timed out")
        };
        var client = Client(handler, allowAnonymous: true);

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetReportSummaryAsync(ScheduleId, CancellationToken.None));

        Assert.IsType<TaskCanceledException>(ex.InnerException);
        Assert.DoesNotContain("da.test", ex.Message);
    }

    [Fact]
    public async Task GetCompletedAcquisition_RoundTripsDatesAndCount()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """
            {
              "totalResourcesAcquired": 12,
              "earliestExecutionDate": "2025-01-02T03:04:05Z",
              "latestExecutionDate": "2025-01-09T10:11:12Z"
            }
            """);
        var created = new List<HttpClient>();
        var client = Client(handler, allowAnonymous: true, created: created);

        var acquisition = await client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None);

        Assert.Equal(
            new Uri($"http://da.test/api/data-acquisition/acquisition-logs/report/{ScheduleId:D}/completed-acquisition"),
            handler.Request!.RequestUri);
        Assert.Equal(DataAcquisitionSummaryClient.CompletedAcquisitionTimeout, created.Single().Timeout);
        Assert.Null(handler.Request.Headers.Authorization);
        Assert.Equal(12, acquisition.TotalResourcesAcquired);
        Assert.Equal(new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc), acquisition.EarliestExecutionDate);
        Assert.Equal(new DateTime(2025, 1, 9, 10, 11, 12, DateTimeKind.Utc), acquisition.LatestExecutionDate);
    }

    [Fact]
    public async Task GetCompletedAcquisition_WhenNotAnonymous_SendsSystemToken()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{ "totalResourcesAcquired": 1 }""");
        var tokens = new Mock<ICreateSystemToken>();
        tokens.Setup(t => t.ExecuteAsync("signing-key", 2)).ReturnsAsync("system-token");
        var client = Client(handler, allowAnonymous: false, signingKey: "signing-key", tokens: tokens.Object);

        await client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None);

        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        Assert.Equal("system-token", handler.Request.Headers.Authorization.Parameter);
    }

    [Fact]
    public async Task GetCompletedAcquisition_NonSuccess_ThrowsWithoutUrlOrBody()
    {
        const string body = "upstream at secret-host.example failed";
        var handler = new StubHandler(HttpStatusCode.NotFound, body);
        var client = Client(handler, allowAnonymous: true);

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None));

        Assert.Contains(ScheduleId.ToString("D"), ex.Message);
        Assert.Contains("404", ex.Message);
        Assert.DoesNotContain("da.test", ex.Message);
        Assert.DoesNotContain("secret-host.example", ex.Message);
        Assert.DoesNotContain(body, ex.Message);
    }

    [Fact]
    public async Task GetCompletedAcquisition_MalformedBody_ThrowsWithoutBody()
    {
        const string body = "{ \"totalResourcesAcquired\": ";
        var handler = new StubHandler(HttpStatusCode.OK, body);
        var client = Client(handler, allowAnonymous: true);

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None));

        Assert.DoesNotContain("totalResourcesAcquired", ex.Message);
        Assert.DoesNotContain("da.test", ex.Message);
    }

    [Fact]
    public async Task GetCompletedAcquisition_MissingUrl_ThrowsBeforeCalling()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var client = Client(handler, allowAnonymous: true, serviceUrl: "");

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None));

        Assert.Null(handler.Request);
        Assert.DoesNotContain("http", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetCompletedAcquisition_CallerCancelled_Rethrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var client = Client(handler, allowAnonymous: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetCompletedAcquisitionAsync(ScheduleId, cts.Token));
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task GetCompletedAcquisition_TimeoutWithoutCallerCancellation_Wraps()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}")
        {
            Throw = new TaskCanceledException("timed out")
        };
        var client = Client(handler, allowAnonymous: true);

        var ex = await Assert.ThrowsAsync<DataAcquisitionUnavailableException>(
            () => client.GetCompletedAcquisitionAsync(ScheduleId, CancellationToken.None));

        Assert.IsType<TaskCanceledException>(ex.InnerException);
        Assert.DoesNotContain("da.test", ex.Message);
    }

    private static DataAcquisitionSummaryClient Client(
        StubHandler handler,
        bool allowAnonymous,
        string? serviceUrl = "http://da.test",
        string? signingKey = null,
        ICreateSystemToken? tokens = null,
        List<HttpClient>? created = null)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() =>
        {
            var http = new HttpClient(handler, disposeHandler: false);
            created?.Add(http);
            return http;
        });

        return new DataAcquisitionSummaryClient(
            NullLogger<DataAcquisitionSummaryClient>.Instance,
            factory.Object,
            Options.Create(new ServiceRegistry { DataAcquisitionServiceUrl = serviceUrl }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = signingKey }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = allowAnonymous }),
            tokens ?? Mock.Of<ICreateSystemToken>());
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public StubHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        public HttpRequestMessage? Request { get; private set; }
        public Exception? Throw { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            if (Throw != null)
            {
                throw Throw;
            }

            return Task.FromResult(new HttpResponseMessage(_status)
            {
                Content = new StringContent(_body, Encoding.UTF8, "application/json"),
                RequestMessage = request
            });
        }
    }
}

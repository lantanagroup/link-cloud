using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using System.Net;
using System.Text;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Admin.BFF.Aggregation;

/// <summary>
/// LEGLINK-1236: clean up is refused up front only for a report that is in progress, which is report status
/// Pending with its end-of-period job run. That one is stopped with abort. The older status beside it is not
/// consulted. Every other refusal is the Report service's, and its answer is passed on.
/// </summary>
[Trait("Category", "UnitTests")]
public class SoftDeleteReportTests
{
    private const string ReportId = "11111111-1111-1111-1111-111111111111";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;

    private static (ReportService report, DataAcquisitionService da) BuildServices(MockHttpMessageHandler handler)
    {
        var registry = Options.Create(new ServiceRegistry
        {
            ReportServiceUrl = "http://report/",
            DataAcquisitionServiceUrl = "http://da/"
        });
        var auth = Options.Create(new AuthenticationSchemaConfig { EnableAnonymousAccess = true });
        var scopeFactory = new Mock<IServiceScopeFactory>().Object;

        var report = new ReportService(
            new Mock<ILogger<ReportService>>().Object,
            new HttpClient(handler) { BaseAddress = new Uri("http://report/") },
            registry, auth, scopeFactory);
        var da = new DataAcquisitionService(
            new Mock<ILogger<DataAcquisitionService>>().Object,
            new HttpClient(handler) { BaseAddress = new Uri("http://da/") },
            registry, auth, scopeFactory);
        return (report, da);
    }

    private static async Task<(int Status, string Body)> ExecuteResultAsync(IResult result)
    {
        var services = new ServiceCollection();
        services.AddProblemDetails();
        services.AddLogging();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = services.BuildServiceProvider(),
            Response = { Body = new MemoryStream() }
        };
        await result.ExecuteAsync(httpContext);
        httpContext.Response.Body.Position = 0;
        using var reader = new StreamReader(httpContext.Response.Body);
        return (httpContext.Response.StatusCode, await reader.ReadToEndAsync());
    }

    private static HttpResponseMessage OkJson(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Theory]
    [InlineData("{\"status\":\"New\",\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":true}")]
    // The older status says the report finished; the report status says it is still in progress, and decides.
    [InlineData("{\"status\":\"Submitted\",\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":true}")]
    [InlineData("{\"Status\":\"EndOfPeriod\",\"ReportStatus\":\"Pending\",\"EndOfReportPeriodJobHasRun\":true}")]
    public async Task Handle_InProgress_Returns409_AndDeletesNothing(string schedule)
    {
        var requests = new List<HttpMethod>();
        var handler = new MockHttpMessageHandler(request =>
        {
            requests.Add(request.Method);
            if (request.Method == HttpMethod.Get)
                return OkJson(schedule);
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await SoftDeleteReport.Handle(_loggerFactory, new DefaultHttpContext(), report, da, ReportId);

        var (status, body) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Contains("currently in progress (report status: Pending)", body);
        Assert.Equal([HttpMethod.Get], requests);
    }

    [Theory]
    // Pending, but still inside its reporting period.
    [InlineData("{\"status\":\"Scheduled\",\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":false}")]
    [InlineData("{\"status\":\"Submitted\",\"reportStatus\":\"Completed\",\"endOfReportPeriodJobHasRun\":true}")]
    [InlineData("{\"status\":\"CompletedNotSubmitted\",\"reportStatus\":\"CompletedNotSubmitted\",\"endOfReportPeriodJobHasRun\":true}")]
    // The older status still says EndOfPeriod for a Failure report, and that must not block its clean up.
    [InlineData("{\"status\":\"EndOfPeriod\",\"reportStatus\":\"Failure\",\"endOfReportPeriodJobHasRun\":true}")]
    public async Task Handle_NotInProgress_SoftDeletesTheReportAndItsLogs(string schedule)
    {
        var deleted = new List<string>();
        var handler = new MockHttpMessageHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
                return OkJson(schedule);
            if (request.Method == HttpMethod.Delete)
            {
                deleted.Add(request.RequestUri!.Host);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
            // The resource cache purge, which is best effort.
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        });

        var (report, da) = BuildServices(handler);
        var result = await SoftDeleteReport.Handle(_loggerFactory, new DefaultHttpContext(), report, da, ReportId);

        Assert.Equal(StatusCodes.Status204NoContent, (await ExecuteResultAsync(result)).Status);
        Assert.Contains("report", deleted);
        Assert.Contains("da", deleted);
    }

    // A report with no status is not in progress as far as the BFF can tell, so the request goes on and the
    // Report service refuses it. Its reason reaches the caller unchanged.
    [Fact]
    public async Task Handle_ReportServiceRefuses_PassesItsReasonOn_AndLeavesTheLogsAlone()
    {
        const string reason = "Report schedule cannot be deleted: its report status is not recorded.";
        var deleted = new List<string>();
        var handler = new MockHttpMessageHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
                return OkJson("{\"status\":\"New\",\"endOfReportPeriodJobHasRun\":true}");
            if (request.Method == HttpMethod.Delete)
            {
                deleted.Add(request.RequestUri!.Host);
                return new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent($"{{\"detail\":\"{reason}\"}}", Encoding.UTF8, "application/problem+json")
                };
            }
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await SoftDeleteReport.Handle(_loggerFactory, new DefaultHttpContext(), report, da, ReportId);

        var (status, body) = await ExecuteResultAsync(result);
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Contains(reason, body);
        Assert.Equal(["report"], deleted);
    }
}

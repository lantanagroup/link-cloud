using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Services;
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

[Trait("Category", "UnitTests")]
public class AbortReportTests
{
    private const string ReportId = "11111111-1111-1111-1111-111111111111";

    // A report that is in progress: Pending, with its end-of-period job run. LEGLINK-1236: abort goes by
    // this, and the older status beside it is not consulted.
    private const string InProgress = "{\"status\":\"New\",\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":true}";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;
    private readonly IOptions<ServiceRegistry> _serviceRegistry;
    private readonly IOptions<AuthenticationSchemaConfig> _authConfig;
    private readonly Mock<IServiceScopeFactory> _mockScopeFactory;

    public AbortReportTests()
    {
        _serviceRegistry = Options.Create(new ServiceRegistry
        {
            ReportServiceUrl = "http://report/",
            DataAcquisitionServiceUrl = "http://da/"
        });
        _authConfig = Options.Create(new AuthenticationSchemaConfig { EnableAnonymousAccess = true });
        _mockScopeFactory = new Mock<IServiceScopeFactory>();
    }

    private (ReportService report, DataAcquisitionService da) BuildServices(MockHttpMessageHandler handler)
    {
        var report = new ReportService(
            new Mock<ILogger<ReportService>>().Object,
            new HttpClient(handler) { BaseAddress = new Uri("http://report/") },
            _serviceRegistry,
            _authConfig,
            _mockScopeFactory.Object);
        var da = new DataAcquisitionService(
            new Mock<ILogger<DataAcquisitionService>>().Object,
            new HttpClient(handler) { BaseAddress = new Uri("http://da/") },
            _serviceRegistry,
            _authConfig,
            _mockScopeFactory.Object);
        return (report, da);
    }

    private static DefaultHttpContext BuildHttpContext() => new();

    private static async Task<int> ExecuteResultAsync(IResult result)
    {
        var services = new ServiceCollection();
        services.AddProblemDetails();
        services.AddLogging();
        var provider = services.BuildServiceProvider();
        var httpContext = new DefaultHttpContext
        {
            RequestServices = provider,
            Response = { Body = new MemoryStream() }
        };
        await result.ExecuteAsync(httpContext);
        return httpContext.Response.StatusCode;
    }

    private static HttpResponseMessage OkJson(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage NoContent() => new(HttpStatusCode.NoContent);

    private static HttpResponseMessage Accepted() => new(HttpStatusCode.Accepted);

    [Fact]
    public async Task Handle_InProgressNew_AbortsAndSoftDeletes()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var cancelCalled = false;
        var deleteScheduleCalled = false;
        var deleteLogsCalled = false;
        var purgeRequestedAfterLogsDeleted = false;
        var abortFlagSetWhenPurgeRequested = false;
        string? deleteSchedulePath = null;
        string? getSchedulePath = null;

        var handler = new MockHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains($"api/schedules/{ReportId}"))
            {
                getSchedulePath = path;
                return OkJson(InProgress);
            }
            if (request.Method == HttpMethod.Post && path.Contains("cancel-by-filter"))
            {
                cancelCalled = true;
                return Accepted();
            }
            if (request.Method == HttpMethod.Delete && path.Contains($"api/schedules/{ReportId}"))
            {
                deleteScheduleCalled = true;
                deleteSchedulePath = path;
                return NoContent();
            }
            if (request.Method == HttpMethod.Delete && path.Contains($"api/data-acquisition/acquisition-logs/report/{ReportId}"))
            {
                deleteLogsCalled = true;
                return NoContent();
            }
            if (request.Method == HttpMethod.Post && path.EndsWith($"api/data-acquisition/acquisition-logs/report/{ReportId}/resource-cache/purge"))
            {
                purgeRequestedAfterLogsDeleted = deleteLogsCalled;
                abortFlagSetWhenPurgeRequested = abort.IsAbortedAsync(null, ReportId).GetAwaiter().GetResult();
                return Accepted();
            }

            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status204NoContent, await ExecuteResultAsync(result));
        // Normalization closes the race with work already running by re-checking this flag, so it must be set
        // before the purge is requested.
        Assert.True(purgeRequestedAfterLogsDeleted);
        Assert.True(abortFlagSetWhenPurgeRequested);
        Assert.True(await abort.IsAbortedAsync(null, ReportId));
        Assert.True(cancelCalled);
        Assert.True(deleteScheduleCalled);
        Assert.Contains("allowInProgress=true", deleteSchedulePath, StringComparison.OrdinalIgnoreCase);
        Assert.True(deleteLogsCalled);
        // An already-deleted schedule must still look missing to abort, so the pre-check doesn't ask for deleted ones.
        Assert.DoesNotContain("includeDeleted", getSchedulePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Handle_PascalCaseSchedule_Aborts()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var handler = new MockHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains($"api/schedules/{ReportId}"))
                return OkJson("{\"Status\":\"EndOfPeriod\",\"ReportStatus\":\"Pending\",\"EndOfReportPeriodJobHasRun\":true}");
            if (request.Method == HttpMethod.Post && path.Contains("cancel-by-filter"))
                return Accepted();
            if (request.Method == HttpMethod.Delete)
                return NoContent();
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status204NoContent, await ExecuteResultAsync(result));
        Assert.True(await abort.IsAbortedAsync(null, ReportId));
    }

    [Theory]
    [InlineData("{\"status\":\"Submitted\",\"reportStatus\":\"Completed\",\"endOfReportPeriodJobHasRun\":true}")]
    [InlineData("{\"status\":\"CompletedNotSubmitted\",\"reportStatus\":\"CompletedNotSubmitted\",\"endOfReportPeriodJobHasRun\":true}")]
    // The older status still says EndOfPeriod for a Failure report, and that must not make it abortable.
    [InlineData("{\"status\":\"EndOfPeriod\",\"reportStatus\":\"Failure\",\"endOfReportPeriodJobHasRun\":true}")]
    [InlineData("{\"status\":\"New\",\"reportStatus\":\"Canceled\",\"endOfReportPeriodJobHasRun\":true}")]
    // Pending, but still inside its reporting period: that one is cleaned up, not aborted.
    [InlineData("{\"status\":\"Scheduled\",\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":false}")]
    [InlineData("{\"status\":\"Scheduled\",\"reportStatus\":\"Pending\"}")]
    // A report from before the status existed, not yet backfilled: there is no fallback to the older status.
    [InlineData("{\"status\":\"New\",\"endOfReportPeriodJobHasRun\":true}")]
    [InlineData("{\"status\":\"New\",\"reportStatus\":null,\"endOfReportPeriodJobHasRun\":true}")]
    public async Task Handle_NotInProgress_Returns409_AndDoesNotAbort(string schedule)
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var handler = new MockHttpMessageHandler(request =>
        {
            if (request.Method == HttpMethod.Get)
                return OkJson(schedule);
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status409Conflict, await ExecuteResultAsync(result));
        Assert.False(await abort.IsAbortedAsync(null, ReportId));
    }

    [Fact]
    public async Task Handle_InvalidId_Returns400()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var handler = new MockHttpMessageHandler(_ => throw new InvalidOperationException("Downstream should not be called"));
        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, "not-a-guid");

        Assert.Equal(StatusCodes.Status400BadRequest, await ExecuteResultAsync(result));
        Assert.False(await abort.IsAbortedAsync(null, "not-a-guid"));
    }

    [Fact]
    public async Task Handle_SoftDeleteFailure_ClearsAbortFlag()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var handler = new MockHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains($"api/schedules/{ReportId}"))
                return OkJson(InProgress);
            if (request.Method == HttpMethod.Post && path.Contains("cancel-by-filter"))
                return Accepted();
            if (request.Method == HttpMethod.Delete && path.Contains($"api/schedules/{ReportId}"))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status500InternalServerError, await ExecuteResultAsync(result));
        Assert.False(await abort.IsAbortedAsync(null, ReportId));
    }

    [Fact]
    public async Task Handle_LogSoftDeleteFails_StillAbortsButDoesNotRequestTheCachePurge()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var purgeRequested = false;
        var handler = new MockHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            if (request.Method == HttpMethod.Get && path.Contains($"api/schedules/{ReportId}"))
                return OkJson(InProgress);
            if (request.Method == HttpMethod.Post && path.Contains("cancel-by-filter"))
                return Accepted();
            if (request.Method == HttpMethod.Delete && path.Contains($"api/schedules/{ReportId}"))
                return NoContent();
            if (request.Method == HttpMethod.Delete && path.Contains($"api/data-acquisition/acquisition-logs/report/{ReportId}"))
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            if (request.Method == HttpMethod.Post && path.Contains("resource-cache/purge"))
            {
                purgeRequested = true;
                return Accepted();
            }

            throw new InvalidOperationException($"Unexpected request: {request.Method} {request.RequestUri}");
        });

        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status204NoContent, await ExecuteResultAsync(result));
        Assert.False(purgeRequested);
    }

    [Fact]
    public async Task Handle_MissingReport_Returns404()
    {
        var abort = new InMemoryPipelineAbortRegistry();
        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var (report, da) = BuildServices(handler);
        var result = await AbortReport.Handle(_loggerFactory, BuildHttpContext(), report, da, abort, ReportId);

        Assert.Equal(StatusCodes.Status404NotFound, await ExecuteResultAsync(result));
        Assert.False(await abort.IsAbortedAsync(null, ReportId));
    }
}

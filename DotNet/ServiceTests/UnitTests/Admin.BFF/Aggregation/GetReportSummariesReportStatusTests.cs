using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.WebUtilities;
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
/// LEGLINK-1236: the Admin UI shows a report's lifecycle status and decides its buttons and its download from
/// that status, the end-of-period flag and the completed date. The BFF reads Report's answer into its own
/// model, so a field missing there is dropped without any error, and the filter must reach Report's search.
/// </summary>
[Trait("Category", "UnitTests")]
public class GetReportSummariesReportStatusTests
{
    private const string CompletedDate = "2027-04-01T02:00:00+00:00";

    private static string Record(string id, string lifecycleJson) =>
        "{\"id\":\"" + id + "\",\"facilityId\":\"facility-1\",\"status\":\"EndOfPeriod\"," +
        "\"reportStartDate\":\"2027-03-01T00:00:00\",\"reportEndDate\":\"2027-03-31T23:59:59\"," + lifecycleJson + "}";

    private static readonly string PageJson =
        "{\"records\":[" +
        Record("33333333-3333-3333-3333-333333333331",
            "\"reportStatus\":\"Completed\",\"endOfReportPeriodJobHasRun\":true,\"completedDate\":\"" + CompletedDate + "\"") + "," +
        Record("33333333-3333-3333-3333-333333333332",
            "\"reportStatus\":\"Pending\",\"endOfReportPeriodJobHasRun\":false,\"completedDate\":null") + "," +
        // A report from before the status existed.
        Record("33333333-3333-3333-3333-333333333333", "\"reportStatus\":null,\"endOfReportPeriodJobHasRun\":true") +
        "],\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":3,\"totalPages\":1}}";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;

    [Fact]
    public async Task Search_ReportStatus_AsksReportForEachOne()
    {
        var harness = new Harness();

        await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report,
            reportStatus: [ReportStatus.Failure, ReportStatus.CompletedNotSubmitted]);

        Assert.Equal(["Failure", "CompletedNotSubmitted"], harness.SearchQuery["reportStatus"].ToArray());
        // The older status filter is a separate parameter, and is not sent in its place.
        Assert.False(harness.SearchQuery.ContainsKey("status"));
    }

    [Fact]
    public async Task Search_NoReportStatus_LeavesTheFilterOut()
    {
        var harness = new Harness();

        await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report);

        Assert.False(harness.SearchQuery.ContainsKey("reportStatus"));
    }

    [Fact]
    public async Task Search_SortByReportStatus_ReachesReport()
    {
        var harness = new Harness();

        await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report, sortBy: "ReportStatus");

        Assert.Equal("ReportStatus", harness.SearchQuery["sortBy"].ToString());
    }

    [Fact]
    public async Task Search_ReturnsWhatDecidesTheButtonsAndTheDownload()
    {
        var harness = new Harness();

        var result = await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        var records = ok.Value!.Records;

        Assert.Equal(ReportStatus.Completed, records[0].ReportStatus);
        Assert.True(records[0].EndOfReportPeriodJobHasRun);
        Assert.Equal(DateTimeOffset.Parse(CompletedDate), records[0].CompletedDate);

        Assert.Equal(ReportStatus.Pending, records[1].ReportStatus);
        Assert.False(records[1].EndOfReportPeriodJobHasRun);
        Assert.Null(records[1].CompletedDate);

        Assert.Null(records[2].ReportStatus);
        Assert.True(records[2].EndOfReportPeriodJobHasRun);
    }

    private sealed class Harness
    {
        public Harness()
        {
            var handler = new MockHttpMessageHandler(request =>
            {
                if (request.RequestUri!.AbsolutePath.EndsWith("/schedules/search", StringComparison.Ordinal))
                {
                    SearchQuery = QueryHelpers.ParseQuery(request.RequestUri.Query)
                        .ToDictionary(p => p.Key, p => p.Value);
                    return Json(PageJson);
                }

                // The per-record census and population counts the list adds.
                return Json("0");
            });

            Report = new ReportService(
                new Mock<ILogger<ReportService>>().Object,
                new HttpClient(handler),
                Options.Create(new ServiceRegistry { ReportServiceUrl = "http://report/" }),
                Options.Create(new AuthenticationSchemaConfig { EnableAnonymousAccess = true }),
                new Mock<IServiceScopeFactory>().Object);
        }

        public ReportService Report { get; }

        public Dictionary<string, Microsoft.Extensions.Primitives.StringValues> SearchQuery { get; private set; } = [];

        private static HttpResponseMessage Json(string json) =>
            new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

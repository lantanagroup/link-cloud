using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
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
/// The stuck-report filter on the BFF's report list: it must reach Report's search, and the stuck date Report
/// returns must reach the Admin UI. The BFF reads Report's answer into its own model, so a field missing
/// there is dropped without any error.
/// </summary>
[Trait("Category", "UnitTests")]
public class GetReportSummariesStuckTests
{
    private const string ReportId = "33333333-3333-3333-3333-333333333333";
    private const string StuckSince = "2027-04-07T23:59:59+00:00";
    private const string PageJson =
        "{\"records\":[{\"id\":\"" + ReportId + "\",\"facilityId\":\"facility-1\",\"status\":\"EndOfPeriod\"," +
        "\"reportStartDate\":\"2027-03-01T00:00:00\",\"reportEndDate\":\"2027-03-31T23:59:59\"," +
        "\"stuckSince\":\"" + StuckSince + "\"}]," +
        "\"metadata\":{\"pageSize\":1,\"pageNumber\":1,\"totalCount\":4,\"totalPages\":4}}";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;

    [Fact]
    public async Task Search_Stuck_AsksReportForStuckReportsOnly()
    {
        var harness = new Harness();

        await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report, stuck: true);

        Assert.Equal("true", harness.SearchQuery["stuck"].ToString());
    }

    [Fact]
    public async Task Search_NotStuck_LeavesTheFilterOut()
    {
        var harness = new Harness();

        await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), harness.Report);

        Assert.False(harness.SearchQuery.ContainsKey("stuck"));
    }

    // The dashboard reads the total from the metadata, and the Reports screen shows the stuck date.
    [Fact]
    public async Task Search_ReturnsTheStuckDateAndTheTotal()
    {
        var harness = new Harness();

        var result = await GetReportSummaries.Search(
            _loggerFactory, new DefaultHttpContext(), harness.Report, pageSize: 1, stuck: true);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        var record = Assert.Single(ok.Value!.Records);
        Assert.Equal(DateTimeOffset.Parse(StuckSince), record.StuckSince);
        Assert.Equal(4, ok.Value.Metadata.TotalCount);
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

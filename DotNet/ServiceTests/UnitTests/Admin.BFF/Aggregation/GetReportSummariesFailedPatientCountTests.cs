using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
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
/// The number of failed patients on the BFF's report list. Report counts them in its schedule search, and
/// the BFF reads Report's answer into its own model, so a field missing there is dropped without any error
/// and the Admin UI could never show that a report has failed patients.
/// </summary>
[Trait("Category", "UnitTests")]
public class GetReportSummariesFailedPatientCountTests
{
    private const string ReportId = "44444444-4444-4444-4444-444444444444";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;

    [Fact]
    public async Task Search_ReturnsTheFailedPatientCountReportSent()
    {
        var report = ReportAnswering(PageWith("\"failedPatientCount\":3,"));

        var result = await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), report);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        Assert.Equal(3, Assert.Single(ok.Value!.Records).FailedPatientCount);
    }

    [Fact]
    public async Task Search_ReturnsZeroWhenNoPatientFailed()
    {
        var report = ReportAnswering(PageWith("\"failedPatientCount\":0,"));

        var result = await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), report);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        Assert.Equal(0, Assert.Single(ok.Value!.Records).FailedPatientCount);
    }

    // A Report that has not counted says nothing, and that must stay "not counted" and not become zero.
    [Fact]
    public async Task Search_LeavesTheCountEmptyWhenReportSentNone()
    {
        var report = ReportAnswering(PageWith(string.Empty));

        var result = await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), report);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        Assert.Null(Assert.Single(ok.Value!.Records).FailedPatientCount);
    }

    private static string PageWith(string failedPatientCount) =>
        "{\"records\":[{\"id\":\"" + ReportId + "\",\"facilityId\":\"facility-1\",\"status\":\"EndOfPeriod\"," +
        failedPatientCount +
        "\"reportStartDate\":\"2027-03-01T00:00:00\",\"reportEndDate\":\"2027-03-31T23:59:59\"}]," +
        "\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":1,\"totalPages\":1}}";

    private static ReportService ReportAnswering(string pageJson)
    {
        var handler = new MockHttpMessageHandler(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/schedules/search", StringComparison.Ordinal)
                ? Json(pageJson)
                // The per-record census and population counts the list adds.
                : Json("0"));

        return new ReportService(
            new Mock<ILogger<ReportService>>().Object,
            new HttpClient(handler),
            Options.Create(new ServiceRegistry { ReportServiceUrl = "http://report/" }),
            Options.Create(new AuthenticationSchemaConfig { EnableAnonymousAccess = true }),
            new Mock<IServiceScopeFactory>().Object);
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

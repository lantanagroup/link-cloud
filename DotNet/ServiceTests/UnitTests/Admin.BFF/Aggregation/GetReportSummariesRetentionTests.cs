using LantanaGroup.Link.LinkAdmin.BFF.Application.Clients;
using LantanaGroup.Link.LinkAdmin.BFF.Application.Models.Configuration;
using LantanaGroup.Link.LinkAdmin.BFF.Presentation.Endpoints.Aggregation.Handlers.Report;
using LantanaGroup.Link.Shared.Application.Enums;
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
/// A report's retention status must reach the Admin UI from both the report list and the single report
/// (LEGLINK-1216). The BFF reads Report's answer into its own model, so a field missing there is dropped
/// without any error, and the UI would show a scrubbed report as an ordinary one.
/// </summary>
[Trait("Category", "UnitTests")]
public class GetReportSummariesRetentionTests
{
    private const string ReportId = "55555555-5555-5555-5555-555555555555";

    private readonly ILoggerFactory _loggerFactory = NullLoggerFactory.Instance;

    [Theory]
    [InlineData("Scrubbed", ReportRetentionStatus.Scrubbed)]
    [InlineData("PendingDeletion", ReportRetentionStatus.PendingDeletion)]
    [InlineData("None", ReportRetentionStatus.None)]
    // A status added by a newer Report must not fail the whole list.
    [InlineData("SomethingNewer", ReportRetentionStatus.None)]
    public async Task Search_ReturnsEachReportsRetentionStatus(string fromReport, ReportRetentionStatus expected)
    {
        var report = CreateReportService(path => path.EndsWith("/schedules/search", StringComparison.Ordinal)
            ? "{\"records\":[" + Schedule(fromReport) + "]," +
              "\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":1,\"totalPages\":1}}"
            : "0");

        var result = await GetReportSummaries.Search(_loggerFactory, new DefaultHttpContext(), report);

        var ok = Assert.IsType<Ok<PagedConfigModel<ScheduledReportListSummary>>>(result);
        Assert.Equal(expected, Assert.Single(ok.Value!.Records).RetentionStatus);
    }

    [Theory]
    [InlineData("Scrubbed", ReportRetentionStatus.Scrubbed)]
    [InlineData("PendingDeletion", ReportRetentionStatus.PendingDeletion)]
    [InlineData("SomethingNewer", ReportRetentionStatus.None)]
    public async Task Get_ReturnsTheReportsRetentionStatus(string fromReport, ReportRetentionStatus expected)
    {
        var report = CreateReportService(path => path.EndsWith("/schedules/" + ReportId, StringComparison.Ordinal)
            ? Schedule(fromReport)
            : "0");

        var result = await GetReportSummaries.Get(_loggerFactory, new DefaultHttpContext(), report, ReportId);

        var ok = Assert.IsType<Ok<ScheduledReportListSummary>>(result);
        Assert.Equal(expected, ok.Value!.RetentionStatus);
    }

    [Theory]
    [InlineData("null", null)]
    [InlineData("\"2027-04-01T00:00:00Z\"", "2027-04-01T00:00:00Z")]
    public async Task Get_ReturnsScheduleSubmissionTimestamp(string timestamp, string? expected)
    {
        var report = CreateReportService(path => path.EndsWith("/schedules/" + ReportId, StringComparison.Ordinal)
            ? $$"""{"id":"{{ReportId}}","facilityId":"facility-1","submitReportDateTime":{{timestamp}}}"""
            : "0");

        var result = await GetReportSummaries.Get(_loggerFactory, new DefaultHttpContext(), report, ReportId);

        var ok = Assert.IsType<Ok<ScheduledReportListSummary>>(result);
        Assert.Equal(expected is not null, ok.Value!.Submitted);
        Assert.Equal(expected, ok.Value.SubmitReportDateTime?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"));
    }

    private static string Schedule(string retentionStatus) =>
        "{\"id\":\"" + ReportId + "\",\"facilityId\":\"facility-1\",\"status\":\"Submitted\"," +
        "\"reportStartDate\":\"2027-03-01T00:00:00\",\"reportEndDate\":\"2027-03-31T23:59:59\"," +
        "\"retentionStatus\":\"" + retentionStatus + "\"}";

    private static ReportService CreateReportService(Func<string, string> jsonForPath)
    {
        var handler = new MockHttpMessageHandler(request =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(jsonForPath(request.RequestUri!.AbsolutePath), Encoding.UTF8, "application/json")
            });

        return new ReportService(
            new Mock<ILogger<ReportService>>().Object,
            new HttpClient(handler),
            Options.Create(new ServiceRegistry { ReportServiceUrl = "http://report/" }),
            Options.Create(new AuthenticationSchemaConfig { EnableAnonymousAccess = true }),
            new Mock<IServiceScopeFactory>().Object);
    }
}

using System.Text;
using Flurl.Http.Testing;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Task = System.Threading.Tasks.Task;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;

namespace UnitTests.LinkSdk;

/// <summary>
/// <see cref="IReportServiceClient.SearchSchedulesAsync"/> against Report's <c>GET /api/schedules/search</c>,
/// and its <c>stuck</c> filter (LEGLINK-1530).
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportServiceClientSearchTests
{
    private const string ScheduleId = "7d9f7c1e-3b1a-4c55-9d7e-2f1e0f4a6b10";
    private const string StuckSince = "2027-04-07T23:59:59+00:00";
    private const string PageJson =
        "{\"records\":[{\"id\":\"" + ScheduleId + "\",\"facilityId\":\"facility-1\",\"status\":\"EndOfPeriod\"," +
        "\"stuckSince\":\"" + StuckSince + "\"}]," +
        "\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":1,\"totalPages\":1}}";

    private const string EmptyPageJson =
        "{\"records\":[],\"metadata\":{\"pageSize\":10,\"pageNumber\":1,\"totalCount\":0,\"totalPages\":0}}";

    // Callers written before the filter existed must keep sending exactly what they sent.
    [Fact]
    public async Task SearchSchedulesAsync_Default_SendsNoStuckFilter()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchSchedulesAsync(ScheduleId);

        var url = new Uri(Assert.Single(http.CallLog).Request.Url.ToString());
        Assert.Equal("/api/schedules/search", url.AbsolutePath);
        Assert.Equal($"?id={ScheduleId}&pageSize=10&pageNumber=1", url.Query);
    }

    [Fact]
    public async Task SearchSchedulesAsync_Stuck_AsksForStuckReportsOnly()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchSchedulesAsync(ScheduleId, stuck: true);

        var url = new Uri(Assert.Single(http.CallLog).Request.Url.ToString());
        Assert.Equal($"?id={ScheduleId}&pageSize=10&pageNumber=1&stuck=true", url.Query);
    }

    [Fact]
    public async Task SearchSchedulesAsync_ReturnsTheStuckDate()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        var response = await client.SearchSchedulesAsync(ScheduleId, stuck: true);

        Assert.True(response.IsSuccessStatusCode);
        var record = Assert.Single(response.Body!.Records);
        Assert.Equal(DateTimeOffset.Parse(StuckSince), record.StuckSince);
    }

    [Fact]
    public async Task SearchFacilitySchedulesAsync_Default_SendsNoStuckFilter()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchFacilitySchedulesAsync(new ReportScheduleSearch { FacilityId = "facility-1" });

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.Contains("facilityId=facility-1", query, StringComparison.Ordinal);
        Assert.DoesNotContain("stuck", query, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SearchFacilitySchedulesAsync_Stuck_AsksForStuckReportsOnly()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        var response = await client.SearchFacilitySchedulesAsync(new ReportScheduleSearch
        {
            Stuck = true,
            PageSize = 1,
            PageNumber = 1
        });

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.Contains("pageSize=1", query, StringComparison.Ordinal);
        Assert.Contains("stuck=true", query, StringComparison.Ordinal);
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(DateTimeOffset.Parse(StuckSince), Assert.Single(response.Body!.Records).StuckSince);
    }

    // LEGLINK-1236: the report status goes as reportStatus, once per value. The older status filter is a
    // different parameter and is not sent unless asked for.
    [Fact]
    public async Task SearchFacilitySchedulesAsync_ReportStatuses_AreSentAsReportStatus()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchFacilitySchedulesAsync(new ReportScheduleSearch
        {
            ReportStatuses =
            [
                LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus.Pending,
                LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus.Failure
            ]
        });

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.Contains("reportStatus=Pending", query, StringComparison.Ordinal);
        Assert.Contains("reportStatus=Failure", query, StringComparison.Ordinal);
        Assert.DoesNotContain("&status=", query, StringComparison.Ordinal);
        Assert.DoesNotContain("?status=", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SearchFacilitySchedulesAsync_Default_SendsNoStatusFilter()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(PageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchFacilitySchedulesAsync(new ReportScheduleSearch { FacilityId = "facility-1" });

        var query = new Uri(Assert.Single(http.CallLog).Request.Url.ToString()).Query;
        Assert.DoesNotContain("status", query, StringComparison.OrdinalIgnoreCase);
    }

    // Report's GET /api/entries/search binds a list, so each status is its own parameter (LEGLINK-1236).
    [Fact]
    public async Task SearchEntriesAsync_PatientReportingStatuses_AreSentOnePerStatus()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(EmptyPageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchEntriesAsync(
            reportScheduleId: ScheduleId,
            patientReportingStatuses: [PatientReportingStatus.Failed, PatientReportingStatus.NotSubmitted]);

        var url = new Uri(Assert.Single(http.CallLog).Request.Url.ToString());
        Assert.Equal("/api/entries/search", url.AbsolutePath);
        Assert.Contains("patientReportingStatuses=Failed&patientReportingStatuses=NotSubmitted", url.Query, StringComparison.Ordinal);
    }

    // Callers written before the filter existed, and an empty list, send no filter at all.
    [Fact]
    public async Task SearchEntriesAsync_NoPatientReportingStatuses_SendsNoFilter()
    {
        using var http = new HttpTest();
        http.RespondWith(() => new StringContent(EmptyPageJson, Encoding.UTF8, "application/json"));
        using var client = CreateClient();

        await client.SearchEntriesAsync(reportScheduleId: ScheduleId);
        await client.SearchEntriesAsync(reportScheduleId: ScheduleId, patientReportingStatuses: []);

        Assert.Equal(2, http.CallLog.Count);
        Assert.All(http.CallLog, call =>
            Assert.DoesNotContain("patientReportingStatuses", call.Request.Url.ToString(), StringComparison.Ordinal));
    }

    private static ReportServiceClient CreateClient() =>
        new(
            Options.Create(new ServiceRegistry { ReportServiceUrl = "http://link.test" }),
            Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
            Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
            new Mock<ICreateSystemToken>().Object);
}

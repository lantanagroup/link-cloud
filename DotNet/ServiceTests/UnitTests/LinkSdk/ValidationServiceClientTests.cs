using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace UnitTests.LinkSdk;

public class ValidationServiceClientTests
{
    [Fact]
    public async System.Threading.Tasks.Task CategoryIssuesPreservesEmptyPageAndPagingParameters()
    {
        const string page = "{\"records\":[],\"metadata\":{\"pageNumber\":2,\"pageSize\":50,\"totalCount\":0,\"totalPages\":0}}";
        using var http = new FakeHttpBoundary(page);
        using var client = Create(http.BaseUrl);
        var response = await client.GetCategoryIssuesAsync("facility", "report", "category", 2, 50);
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(page, response.Body);
        var request = http.SingleRequest();
        Assert.Equal("/api/validation/facilities/facility/reports/report/categories/category/issues", request.Path);
        Assert.Contains("pageNumber=2", request.Query);
        Assert.Contains("pageSize=50", request.Query);
    }

    [Fact]
    public async System.Threading.Tasks.Task CsvCopiesIntoDestinationAndLeavesItOpen()
    {
        const string csv = "patientId,message\r\npatient,finding\r\n";
        using var http = new FakeHttpBoundary(csv);
        using var client = Create(http.BaseUrl);
        using var destination = new MemoryStream();
        var id = Guid.NewGuid();
        var response = await client.CopyValidationResultsCsvAsync("facility", id, destination);
        Assert.True(response.IsSuccessStatusCode);
        Assert.True(destination.CanWrite);
        Assert.Equal(csv, System.Text.Encoding.UTF8.GetString(destination.ToArray()));
        Assert.Equal($"/api/validation/facilities/facility/reports/{id:D}/results.csv", http.SingleRequest().Path);
    }

    [Fact]
    public async System.Threading.Tasks.Task CsvPreservesProblemResponseWithoutWritingItToDestination()
    {
        const string problem = "{\"status\":400,\"detail\":\"Invalid Id format\"}";
        using var http = new FakeHttpBoundary(problem, 400);
        using var client = Create(http.BaseUrl);
        using var destination = new MemoryStream();
        var response = await client.CopyValidationResultsCsvAsync("facility", Guid.NewGuid(), destination);
        Assert.Equal(400, response.StatusCode);
        Assert.Equal(problem, response.RawBody);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async System.Threading.Tasks.Task CsvHonorsCancellationBeforeSendingRequest()
    {
        using var http = new FakeHttpBoundary("");
        using var client = Create(http.BaseUrl);
        using var destination = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.CopyValidationResultsCsvAsync("facility", Guid.NewGuid(), destination, cancellation.Token));
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricSettingsDeserializesPipelineConfiguration()
    {
        const string json = """
        {
            "status": 200,
            "message": "Rubric settings fetched successfully",
            "timestamp": "2026-12-07T17:00:00.000Z",
            "data": {
                "dryRunRequiredForPublish": true,
                "pipelineRubricId": "piqi.core",
                "pipelineEnabled": true,
                "pipelineShadowEnabled": false
            }
        }
        """;

        using var http = new FakeHttpBoundary(json);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricSettingsAsync();

        Assert.Equal(200, response.StatusCode);
        Assert.NotNull(response.Body);
        Assert.Equal(200, response.Body.Status);
        Assert.NotNull(response.Body.Data);
        Assert.Equal("piqi.core", response.Body.Data.PipelineRubricId);
        Assert.True(response.Body.Data.PipelineEnabled);
        Assert.False(response.Body.Data.PipelineShadowEnabled);
        Assert.True(response.Body.Data.DryRunRequiredForPublish);

        Assert.Equal(
            "/api/validation/rubrics/$settings",
            http.SingleRequest().Path);
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricDeserializesPublishedVersion()
    {
        const string json = """
        {
            "status": 200,
            "message": "Rubric fetched successfully",
            "data": {
                "rubricId": "piqi.core",
                "title": "Core Rubric",
                "latestPublishedSemver": "1.0.0",
                "versions": [
                    {
                        "rubricVersionId": 10,
                        "rubricId": "piqi.core",
                        "semver": "1.0.0",
                        "status": "PUBLISHED"
                    },
                    {
                        "rubricVersionId": 11,
                        "rubricId": "piqi.core",
                        "semver": "2.0.0",
                        "status": "DRAFT"
                    }
                ]
            }
        }
        """;

        using var http = new FakeHttpBoundary(json);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricAsync("piqi.core");

        Assert.Equal(200, response.StatusCode);
        Assert.NotNull(response.Body);
        Assert.NotNull(response.Body.Data);

        var rubric = response.Body.Data;

        Assert.Equal("piqi.core", rubric.RubricId);
        Assert.Equal("1.0.0", rubric.LatestPublishedSemver);
        Assert.NotNull(rubric.Versions);
        Assert.Equal(2, rubric.Versions.Count);

        var published = Assert.Single(
            rubric.Versions,
            version => version.Semver == rubric.LatestPublishedSemver);

        Assert.Equal(10L, published.RubricVersionId);
        Assert.Equal("PUBLISHED", published.Status);

        Assert.Equal(
            "/api/validation/rubrics/piqi.core",
            http.SingleRequest().Path);
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricResultsDeserializesReportExecutionEvidence()
    {
        const string json = """
        {
            "content": [
                {
                    "requestId": "11111111-1111-1111-1111-111111111111",
                    "resultId": 1,
                    "rubricId": "piqi.core",
                    "rubricVersionId": 10,
                    "correlationId": "correlation-1",
                    "subject": {
                        "facilityId": "facility",
                        "reportId": "report",
                        "patientId": "patient"
                    },
                    "status": "ACCEPTABLE_WITH_WARNINGS",
                    "summary": {
                        "errorCount": 0,
                        "warningCount": 2,
                        "informationCount": 1
                    },
                    "trace": {
                        "requestedAt": "2026-12-07T17:00:00Z",
                        "completedAt": "2026-12-07T17:00:01Z",
                        "durationMs": 1000
                    },
                    "hasExecutionErrors": false
                }
            ],
            "page": 0,
            "size": 20,
            "totalElements": 1,
            "totalPages": 1
        }
        """;

        using var http = new FakeHttpBoundary(json);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricResultsAsync(
            "facility", "report");

        Assert.Equal(200, response.StatusCode);
        Assert.NotNull(response.Body);

        var page = response.Body;

        Assert.Equal(0, page.Page);
        Assert.Equal(20, page.Size);
        Assert.Equal(1L, page.TotalElements);
        Assert.Equal(1, page.TotalPages);
        Assert.NotNull(page.Content);

        var result = Assert.Single(page.Content);

        Assert.Equal(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            result.RequestId);

        Assert.Equal(1L, result.ResultId);
        Assert.Equal("piqi.core", result.RubricId);
        Assert.Equal(10L, result.RubricVersionId);
        Assert.Equal("correlation-1", result.CorrelationId);
        Assert.Equal("ACCEPTABLE_WITH_WARNINGS", result.Status);
        Assert.False(result.HasExecutionErrors);

        Assert.NotNull(result.Subject);
        Assert.Equal("facility", result.Subject.FacilityId);
        Assert.Equal("report", result.Subject.ReportId);
        Assert.Equal("patient", result.Subject.PatientId);

        Assert.NotNull(result.Summary);
        Assert.Equal(0, result.Summary.ErrorCount);
        Assert.Equal(2, result.Summary.WarningCount);
        Assert.Equal(1, result.Summary.InformationCount);

        Assert.NotNull(result.Trace);
        Assert.Equal(
            DateTimeOffset.Parse("2026-12-07T17:00:00Z"),
            result.Trace.RequestedAt);
        Assert.Equal(
            DateTimeOffset.Parse("2026-12-07T17:00:01Z"),
            result.Trace.CompletedAt);
        Assert.Equal(1000L, result.Trace.DurationMs);

        var request = http.SingleRequest();

        Assert.Equal("/api/validation/requests", request.Path);
        Assert.Contains("facilityId=facility", request.Query);
        Assert.Contains("reportId=report", request.Query);
        Assert.Contains("page=0", request.Query);
        Assert.Contains("size=20", request.Query);
        Assert.DoesNotContain("patientId=", request.Query);
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricResultsPreservesPatientFilterAndEmptyPage()
    {
        const string json = """
        {
            "content": [],
            "page": 1,
            "size": 50,
            "totalElements": 0,
            "totalPages": 0
        }
        """;

        using var http = new FakeHttpBoundary(json);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricResultsAsync(
            "facility",
            "report",
            patientId: "patient",
            page: 1,
            size: 50);

        Assert.Equal(200, response.StatusCode);
        Assert.NotNull(response.Body);
        Assert.NotNull(response.Body.Content);
        Assert.Empty(response.Body.Content);
        Assert.Equal(1, response.Body.Page);
        Assert.Equal(50, response.Body.Size);
        Assert.Equal(0L, response.Body.TotalElements);
        Assert.Equal(0, response.Body.TotalPages);

        var request = http.SingleRequest();

        Assert.Equal("/api/validation/requests", request.Path);
        Assert.Contains("facilityId=facility", request.Query);
        Assert.Contains("reportId=report", request.Query);
        Assert.Contains("patientId=patient", request.Query);
        Assert.Contains("page=1", request.Query);
        Assert.Contains("size=50", request.Query);
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricResultsDistinguishesExecutionErrorsFromMissingEvidence()
    {
        const string json = """
        {
            "content": [
                {
                    "resultId": 1,
                    "status": "UNACCEPTABLE",
                    "hasExecutionErrors": false
                },
                {
                    "resultId": 2,
                    "status": "UNACCEPTABLE",
                    "hasExecutionErrors": true
                },
                {
                    "resultId": 3,
                    "status": "UNACCEPTABLE"
                }
            ],
            "page": 0,
            "size": 20,
            "totalElements": 3,
            "totalPages": 1
        }
        """;

        using var http = new FakeHttpBoundary(json);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricResultsAsync(
            "facility", "report");

        Assert.Equal(200, response.StatusCode);
        Assert.NotNull(response.Body);
        Assert.NotNull(response.Body.Content);

        var results = response.Body.Content;

        Assert.Equal(3, results.Count);
        Assert.False(results[0].HasExecutionErrors);
        Assert.True(results[1].HasExecutionErrors);
        Assert.Null(results[2].HasExecutionErrors);
    }

    [Fact]
    public async System.Threading.Tasks.Task GetRubricSettingsPreservesForbiddenResponse()
    {
        const string json = """
        {
            "status": 403,
            "message": "You do not have permission to do this."
        }
        """;

        using var http = new FakeHttpBoundary(json, 403);
        using var client = Create(http.BaseUrl);

        var response = await client.GetRubricSettingsAsync();

        Assert.Equal(403, response.StatusCode);
        Assert.False(response.IsSuccessStatusCode);
        Assert.Null(response.Body);
        Assert.Equal(json, response.RawBody);
    }

    [Theory]
    [InlineData(-1, 20)]
    [InlineData(0, 0)]
    [InlineData(0, 101)]
    public async System.Threading.Tasks.Task GetRubricResultsRejectsInvalidPagination(
        int page, int size)
    {
        using var http = new FakeHttpBoundary("");
        using var client = Create(http.BaseUrl);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetRubricResultsAsync(
                "facility",
                "report",
                page: page,
                size: size));
    }

    private static ValidationServiceClient Create(string url) => new(
        Options.Create(new ServiceRegistry { ValidationServiceUrl = url }),
        Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
        Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
        new Mock<ICreateSystemToken>().Object);
}

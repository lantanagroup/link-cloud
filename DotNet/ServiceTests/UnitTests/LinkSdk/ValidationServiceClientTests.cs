using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.Validation;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.LinkSdk;

[Trait("Category", "UnitTests")]
public class ValidationServiceClientTests
{
    [Fact]
    public async Task UpdateCategoryAsync_SendsCamelCaseJson()
    {
        using var http = new FakeHttpBoundary(string.Empty, 204);
        using var client = CreateClient(http.BaseUrl);

        await client.UpdateCategoryAsync(new ValidationCategoryApiModel
        {
            Id = "lab.rule",
            Title = "Lab",
            Severity = "WARNING",
            Acceptable = true,
            Submit = false,
            Review = true,
            Guidance = "Check the code."
        });
        var request = http.SingleRequest();

        Assert.Equal("PUT", request.Method);
        Assert.Equal("/api/validation/category/lab.rule", request.Path);
        Assert.Contains("\"id\":\"lab.rule\"", request.Body);
        Assert.Contains("\"submit\":false", request.Body);
        Assert.DoesNotContain("\"Submit\"", request.Body);
        Assert.DoesNotContain("\"Id\"", request.Body);
    }

    [Fact]
    public async Task UploadPackageAsync_SendsOctetStreamToThePackageRoute()
    {
        using var http = new FakeHttpBoundary(string.Empty, 204);
        using var client = CreateClient(http.BaseUrl);

        await client.UploadPackageAsync("nhsn.ig", [1, 2, 3]);
        var request = http.SingleRequest();

        Assert.Equal("PUT", request.Method);
        Assert.Equal("/api/validation/artifact/PACKAGE/nhsn.ig", request.Path);
        Assert.Equal("application/octet-stream", request.ContentType);
    }

    [Fact]
    public async Task Dependencies_Export_AndRules_UseTheValidationRoutes()
    {
        using (var http = new FakeHttpBoundary("[]"))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.GetAllDependenciesAsync();
            Assert.Equal("/api/validation/artifact/tx-dependencies", http.SingleRequest().Path);
        }

        using (var http = new FakeHttpBoundary("[]"))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.GetPackageDependenciesAsync("nhsn.ig");
            Assert.Equal("/api/validation/artifact/PACKAGE/nhsn.ig/tx-dependencies", http.SingleRequest().Path);
        }

        using (var http = new FakeHttpBoundary("[]"))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.ExportCategoriesAsync();
            var request = http.SingleRequest();
            Assert.Equal("GET", request.Method);
            Assert.Equal("/api/validation/category/$bulk-export", request.Path);
        }

        using (var http = new FakeHttpBoundary(string.Empty, 204))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.ImportCategoriesAsync("[{\"id\":\"lab.rule\"}]");
            var request = http.SingleRequest();
            Assert.Equal("POST", request.Method);
            Assert.Equal("/api/validation/category/$bulk-import", request.Path);
            Assert.Contains("lab.rule", request.Body);
        }

        using (var http = new FakeHttpBoundary(string.Empty, 204))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.SaveCategoryRuleAsync("lab.rule", "{\"field\":\"CODE\",\"regex\":\"^a\",\"inverted\":false}");
            var request = http.SingleRequest();
            Assert.Equal("PUT", request.Method);
            Assert.Equal("/api/validation/category/lab.rule/rule", request.Path);
            Assert.Contains("\"field\":\"CODE\"", request.Body);
        }

        using (var http = new FakeHttpBoundary(string.Empty, 204))
        {
            using var client = CreateClient(http.BaseUrl);
            await client.DeleteCategoryRuleAsync(12);
            var request = http.SingleRequest();
            Assert.Equal("DELETE", request.Method);
            Assert.Equal("/api/validation/category/12", request.Path);
        }
    }

    [Fact]
    public async Task CategoryIssuesPreservesEmptyPageAndPagingParameters()
    {
        const string page = "{\"records\":[],\"metadata\":{\"pageNumber\":2,\"pageSize\":50,\"totalCount\":0,\"totalPages\":0}}";
        using var http = new FakeHttpBoundary(page);
        using var client = CreateClient(http.BaseUrl);
        var response = await client.GetCategoryIssuesAsync("facility", "report", "category", 2, 50);
        Assert.Equal(200, response.StatusCode);
        Assert.Equal(page, response.Body);
        var request = http.SingleRequest();
        Assert.Equal("/api/validation/facilities/facility/reports/report/categories/category/issues", request.Path);
        Assert.Contains("pageNumber=2", request.Query);
        Assert.Contains("pageSize=50", request.Query);
    }

    [Fact]
    public async Task CsvCopiesIntoDestinationAndLeavesItOpen()
    {
        const string csv = "patientId,message\r\npatient,finding\r\n";
        using var http = new FakeHttpBoundary(csv);
        using var client = CreateClient(http.BaseUrl);
        using var destination = new MemoryStream();
        var id = Guid.NewGuid();
        var response = await client.CopyValidationResultsCsvAsync("facility", id, destination);
        Assert.True(response.IsSuccessStatusCode);
        Assert.True(destination.CanWrite);
        Assert.Equal(csv, System.Text.Encoding.UTF8.GetString(destination.ToArray()));
        Assert.Equal($"/api/validation/facilities/facility/reports/{id:D}/results.csv", http.SingleRequest().Path);
    }

    [Fact]
    public async Task CsvPreservesProblemResponseWithoutWritingItToDestination()
    {
        const string problem = "{\"status\":400,\"detail\":\"Invalid Id format\"}";
        using var http = new FakeHttpBoundary(problem, 400);
        using var client = CreateClient(http.BaseUrl);
        using var destination = new MemoryStream();
        var response = await client.CopyValidationResultsCsvAsync("facility", Guid.NewGuid(), destination);
        Assert.Equal(400, response.StatusCode);
        Assert.Equal(problem, response.RawBody);
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task CsvHonorsCancellationBeforeSendingRequest()
    {
        using var http = new FakeHttpBoundary("");
        using var client = CreateClient(http.BaseUrl);
        using var destination = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.CopyValidationResultsCsvAsync("facility", Guid.NewGuid(), destination, cancellation.Token));
    }

    [Fact]
    public async Task GetRubricSettingsDeserializesPipelineConfiguration()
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
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricDeserializesPublishedVersion()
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
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricResultsDeserializesReportExecutionEvidence()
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
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricResultsPreservesPatientFilterAndEmptyPage()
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
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricResultsDistinguishesExecutionErrorsFromMissingEvidence()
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
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricSettingsPreservesForbiddenResponse()
    {
        const string json = """
        {
            "status": 403,
            "message": "You do not have permission to do this."
        }
        """;

        using var http = new FakeHttpBoundary(json, 403);
        using var client = CreateClient(http.BaseUrl);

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
    public async Task GetRubricResultsRejectsInvalidPagination(
        int page, int size)
    {
        using var http = new FakeHttpBoundary("");
        using var client = CreateClient(http.BaseUrl);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.GetRubricResultsAsync(
                "facility",
                "report",
                page: page,
                size: size));
    }

    private static ValidationServiceClient CreateClient(string baseUrl) => new(
        Options.Create(new ServiceRegistry { ValidationServiceUrl = baseUrl }),
        Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
        Options.Create(new LinkTokenServiceSettings { SigningKey = "test" }),
        new Mock<ICreateSystemToken>().Object);
}

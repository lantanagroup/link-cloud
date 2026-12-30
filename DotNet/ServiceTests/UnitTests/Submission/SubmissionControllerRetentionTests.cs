using System.Text.Json;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Interfaces;
using LantanaGroup.Link.Submission.Application.Services;
using LantanaGroup.Link.Submission.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Submission;

/// <summary>
/// The report download is refused once the report's clinical data is pending deletion or has been removed
/// (LEGLINK-1216). The check has to come before the schedule's payload root is read: a scrubbed report may
/// have none, and that used to be an unhandled error.
/// </summary>
[Trait("Category", "UnitTests")]
public class SubmissionControllerRetentionTests
{
    private const string ReportId = "44444444-4444-4444-4444-444444444444";

    // A report whose files are whole: the Report service stamps this once the manifest is written.
    private const string Completed = "\"completedDate\":\"2026-12-01T00:00:00+00:00\"";

    [Theory]
    [InlineData("Scrubbed", false, ReportRetentionStatusExtensions.ScrubbedDetail)]
    [InlineData("Scrubbed", true, ReportRetentionStatusExtensions.ScrubbedDetail)]
    [InlineData("PendingDeletion", false, ReportRetentionStatusExtensions.PendingDeletionDetail)]
    [InlineData("PendingDeletion", true, ReportRetentionStatusExtensions.PendingDeletionDetail)]
    public async Task DownloadReport_ClinicalDataUnavailable_Returns409WithTheReason(
        string retentionStatus, bool external, string expectedReason)
    {
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"payloadRootUri\":\"root\",\"reportTypes\":[\"ACH\"],\"retentionStatus\":\"{retentionStatus}\"}}");

        var result = await harness.Controller.DownloadReport("facility-1", ReportId, external);

        var problem = AssertConflict(result);
        Assert.StartsWith(expectedReason, problem.Detail);
        Assert.EndsWith("It can no longer be downloaded.", problem.Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    // LEGLINK-1213 may clear the payload root when it deletes the bundles. That must read as "removed", not as a 500.
    [Fact]
    public async Task DownloadReport_ScrubbedWithNoPayloadRoot_Returns409()
    {
        var harness = new Harness($"{{\"id\":\"{ReportId}\",\"payloadRootUri\":null,\"retentionStatus\":\"Scrubbed\"}}");

        var result = await harness.Controller.DownloadReport("facility-1", ReportId);

        AssertConflict(result);
    }

    [Theory]
    [InlineData(LifecycleReportStatus.Completed, ",\"retentionStatus\":\"None\"")]
    [InlineData(LifecycleReportStatus.CompletedNotSubmitted, "")]
    public async Task DownloadReport_ClinicalDataAvailable_IsNotRefused(LifecycleReportStatus status, string retentionStatusJson)
    {
        // The older status still says the report is in progress, to show that it is not what decides.
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"status\":{(int)ScheduleStatus.EndOfPeriod},\"reportStatus\":\"{status}\",{Completed},\"payloadRootUri\":\"root\",\"reportTypes\":[\"ACH\"]{retentionStatusJson}}}");
        harness.Storage.Setup(s => s.HasInternalClient()).Returns(true);

        var result = await harness.Controller.DownloadReport("facility-1", ReportId);

        // The ZIP result, which writes the archive when the response is executed.
        Assert.IsNotType<ObjectResult>(result);
        harness.Storage.Verify(s => s.HasInternalClient(), Times.Once);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadReport_IncompleteReport_ReturnsConflict(bool external)
    {
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"status\":{(int)ScheduleStatus.New},\"reportStatus\":\"Pending\",\"payloadRootUri\":\"root\"}}");

        var result = await harness.Controller.DownloadReport("facility-1", ReportId, external);

        Assert.Equal("This report has not completed.", AssertConflict(result).Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    // LEGLINK-1236: the download goes by the report's lifecycle status and its completed date. The older
    // status is not consulted, so a report it calls Submitted is still refused when the new one disagrees.
    [Theory]
    // A Failure report never gets a manifest.
    [InlineData("\"reportStatus\":\"Failure\"," + Completed)]
    [InlineData("\"reportStatus\":\"Canceled\"," + Completed)]
    // Completed as soon as the last patient is final, but its files are not whole yet.
    [InlineData("\"reportStatus\":\"Completed\"")]
    [InlineData("\"reportStatus\":\"CompletedNotSubmitted\",\"completedDate\":null")]
    // A report from before the status existed, not yet backfilled.
    [InlineData(Completed)]
    public async Task DownloadReport_NotCompletedByTheReportStatus_ReturnsConflict_WhateverTheOlderStatusSays(string lifecycleJson)
    {
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"status\":{(int)ScheduleStatus.Submitted},{lifecycleJson},\"payloadRootUri\":\"root\",\"reportTypes\":[\"ACH\"]}}");

        var result = await harness.Controller.DownloadReport("facility-1", ReportId);

        Assert.Equal("This report has not completed.", AssertConflict(result).Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadReport_PartialOption_OnlyAllowsInternalDownloads(bool external)
    {
        var harness = new Harness("""{"status":"EndOfPeriod","reportStatus":"Pending","payloadRootUri":"root"}""");
        harness.Storage.Setup(s => s.HasInternalClient()).Returns(true);

        var result = await harness.Controller.DownloadReport("facility-1", ReportId, external, allowPartial: true);

        if (external)
        {
            Assert.Equal("This report has not completed.", AssertConflict(result).Detail);
            harness.Storage.VerifyNoOtherCalls();
        }
        else
        {
            Assert.IsNotType<ObjectResult>(result);
            harness.Storage.Verify(s => s.HasInternalClient(), Times.Once);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task DownloadReport_PartialOption_WithMissingPayloadRoot_Returns404(string? payloadRootUri)
    {
        var harness = new Harness(JsonSerializer.Serialize(new
        {
            status = "EndOfPeriod",
            payloadRootUri
        }));

        var result = await harness.Controller.DownloadReport(
            "facility-1", ReportId, external: false, allowPartial: true);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(StatusCodes.Status404NotFound, problem.Status);
        Assert.Equal("This report has no stored files available for diagnostics.", problem.Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData("PendingDeletion")]
    [InlineData("Scrubbed")]
    public async Task DownloadReport_PartialOption_StillBlocksRetention(string retentionStatus)
    {
        var harness = new Harness($$"""{"status":"EndOfPeriod","payloadRootUri":"root","retentionStatus":"{{retentionStatus}}"}""");

        AssertConflict(await harness.Controller.DownloadReport("facility-1", ReportId, allowPartial: true));
        harness.Storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DownloadReport_ReportServiceFailure_PropagatesStatusCode()
    {
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"payloadRootUri\":\"root\",\"reportTypes\":[\"ACH\"]}}",
            StatusCodes.Status503ServiceUnavailable);

        var result = await harness.Controller.DownloadReport("facility-1", ReportId);

        var status = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, status.StatusCode);
    }

    private static ProblemDetails AssertConflict(IActionResult result)
    {
        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal(StatusCodes.Status409Conflict, problem.Status);
        return problem;
    }

    private sealed class Harness
    {
        public Harness(string scheduleJson, int responseStatus = StatusCodes.Status200OK)
        {
            var config = Options.Create(new SubmissionServiceConfig());
            var reportClient = new Mock<IReportServiceClient>();
            reportClient
                .Setup(client => client.GetScheduleAsync(
                    It.IsAny<string>(), It.IsAny<CancellationToken>(), It.IsAny<bool>()))
                .ReturnsAsync(new LinkApiResponse<ReportScheduleApiModel>
                {
                    StatusCode = responseStatus,
                    Body = JsonSerializer.Deserialize<ReportScheduleApiModel>(scheduleJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                });

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddControllers();

            Controller = new SubmissionController(
                NullLogger<SubmissionController>.Instance,
                config,
                new PathNamingService(config, NullLogger<PathNamingService>.Instance),
                reportClient.Object,
                Storage.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() }
                }
            };
        }

        public SubmissionController Controller { get; }

        public Mock<IStorageService> Storage { get; } = new();
    }
}

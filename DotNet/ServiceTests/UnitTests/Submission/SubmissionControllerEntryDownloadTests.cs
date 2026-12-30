using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Interfaces;
using LantanaGroup.Link.Submission.Application.Services;
using LantanaGroup.Link.Submission.Controllers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Submission;

/// <summary>
/// One patient's files download by the patient's Reporting Status (LEGLINK-1236). The older submission
/// status is not consulted: several tests set it to the opposite of the outcome to show that.
/// </summary>
[Trait("Category", "UnitTests")]
public class SubmissionControllerEntryDownloadTests
{
    private const string EntryId = "44444444-4444-4444-4444-444444444444";
    private const string ScheduleId = "55555555-5555-5555-5555-555555555555";

    [Theory]
    [InlineData(PatientReportingStatus.Submitted)]
    [InlineData(PatientReportingStatus.NotSubmitted)]
    public async Task DownloadReportEntryFiles_WritesEntryArtifactsToZipAttachment(PatientReportingStatus status)
    {
        var harness = new Harness(
            new ReportEntryApiModel
            {
                Id = Guid.Parse(EntryId),
                PatientId = "patient-1",
                // Still mid-submission by the older status, which no longer decides.
                SubmissionStatus = SubmissionStatus.Submitting,
                PatientReportingStatus = status,
                ReportScheduleId = Guid.Parse(ScheduleId),
                AggregateReportBlobName = "report/patient-1.ndjson",
                MeasureReports =
                [
                    new EntryMeasureReportApiModel
                    {
                        ReportType = "ACH",
                        MeasureReportFileName = "report/patient-1-ACH.mr"
                    },
                    new EntryMeasureReportApiModel
                    {
                        ReportType = "OTHER",
                        MeasureReportFileName = "report/patient-1-extra.txt"
                    }
                ]
            },
            new ReportScheduleApiModel
            {
                Id = Guid.Parse(ScheduleId),
                PayloadRootUri = "https://storage.example/container/report"
            });
        harness.Storage.Setup(storage => storage.HasInternalClient()).Returns(true);
        harness.Storage
            .Setup(storage => storage.WriteReportEntryAsZipAsync(
                It.IsAny<string>(),
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<Stream>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var result = await harness.Controller.DownloadReportEntryFiles(EntryId);
        var httpContext = new DefaultHttpContext
        {
            RequestServices = harness.Services,
            Response = { Body = new MemoryStream() }
        };
        await result.ExecuteResultAsync(new ActionContext(httpContext, new RouteData(), new ControllerActionDescriptor()));

        Assert.Equal(StatusCodes.Status200OK, httpContext.Response.StatusCode);
        Assert.Equal("application/zip", httpContext.Response.ContentType);
        Assert.Equal("attachment; filename=patient-1.zip", httpContext.Response.Headers.ContentDisposition.ToString());
        harness.Storage.Verify(storage => storage.WriteReportEntryAsZipAsync(
            "https://storage.example/container/report",
            It.Is<IReadOnlyCollection<string>>(names => names.SequenceEqual(
                new[] { "report/patient-1.ndjson", "report/patient-1-ACH.mr" }, StringComparer.Ordinal)),
            It.IsAny<Stream>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DownloadReportEntryFiles_ClinicalDataUnavailable_ReturnsConflict()
    {
        var harness = new Harness(
            new ReportEntryApiModel
            {
                Id = Guid.Parse(EntryId),
                ReportScheduleId = Guid.Parse(ScheduleId)
            },
            new ReportScheduleApiModel
            {
                Id = Guid.Parse(ScheduleId),
                RetentionStatus = ReportRetentionStatus.Scrubbed
            });

        var result = await harness.Controller.DownloadReportEntryFiles(EntryId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Contains("It can no longer be downloaded.", problem.Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Theory]
    // A patient from before the Reporting Status existed, not yet backfilled.
    [InlineData(null)]
    [InlineData(PatientReportingStatus.Validation)]
    [InlineData(PatientReportingStatus.Submission)]
    [InlineData(PatientReportingStatus.Failed)]
    [InlineData(PatientReportingStatus.NotReportable)]
    public async Task DownloadReportEntryFiles_IncompleteEntryWithArtifacts_ReturnsConflict(PatientReportingStatus? status)
    {
        var harness = new Harness(
            new ReportEntryApiModel
            {
                Id = Guid.Parse(EntryId),
                ReportScheduleId = Guid.Parse(ScheduleId),
                // Submitted by the older status, which no longer decides.
                SubmissionStatus = SubmissionStatus.Submitted,
                PatientReportingStatus = status,
                AggregateReportBlobName = "report/patient-1.ndjson"
            },
            new ReportScheduleApiModel
            {
                Id = Guid.Parse(ScheduleId),
                PayloadRootUri = "https://storage.example/container/report"
            });

        var result = await harness.Controller.DownloadReportEntryFiles(EntryId);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("This report entry has not completed.", problem.Detail);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DownloadReportEntryFiles_NoArtifacts_ReturnsNotFound()
    {
        var harness = new Harness(
            new ReportEntryApiModel
            {
                Id = Guid.Parse(EntryId),
                ReportScheduleId = Guid.Parse(ScheduleId),
                PatientReportingStatus = PatientReportingStatus.Submitted
            },
            new ReportScheduleApiModel
            {
                Id = Guid.Parse(ScheduleId),
                PayloadRootUri = "https://storage.example/container/report"
            });

        var result = await harness.Controller.DownloadReportEntryFiles(EntryId);

        var objectResult = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("not-a-guid")]
    public async Task DownloadReportEntryFiles_InvalidId_ReturnsBadRequest(string id)
    {
        var harness = new Harness(new ReportEntryApiModel(), new ReportScheduleApiModel());

        Assert.IsType<BadRequestObjectResult>(await harness.Controller.DownloadReportEntryFiles(id));
        harness.ReportClient.VerifyNoOtherCalls();
        harness.Storage.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, StatusCodes.Status404NotFound)]
    [InlineData(true, StatusCodes.Status503ServiceUnavailable)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, StatusCodes.Status200OK)]
    [InlineData(true, StatusCodes.Status200OK)]
    public async Task DownloadReportEntryFiles_MetadataFailure_StopsBeforeStorage(bool scheduleLookup, int status)
    {
        var harness = new Harness(new ReportEntryApiModel { ReportScheduleId = Guid.Parse(ScheduleId) },
            new ReportScheduleApiModel());

        if (scheduleLookup)
        {
            harness.ReportClient.Setup(client => client.GetScheduleAsync(
                    ScheduleId, It.IsAny<CancellationToken>(), It.IsAny<bool>()))
                .ReturnsAsync(new LinkApiResponse<ReportScheduleApiModel> { StatusCode = status });
        }
        else
        {
            harness.ReportClient.Setup(client => client.GetEntryByIdAsync(EntryId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new LinkApiResponse<ReportEntryApiModel> { StatusCode = status });
        }

        switch (status)
        {
            case 0:
                await Assert.ThrowsAsync<HttpRequestException>(() => harness.Controller.DownloadReportEntryFiles(EntryId));
                break;
            case StatusCodes.Status200OK:
                await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Controller.DownloadReportEntryFiles(EntryId));
                break;
            default:
                var result = Assert.IsType<ObjectResult>(await harness.Controller.DownloadReportEntryFiles(EntryId));
                Assert.Equal(status, result.StatusCode);
                break;
        }

        harness.ReportClient.Verify(client => client.GetScheduleAsync(
            ScheduleId, It.IsAny<CancellationToken>(), It.IsAny<bool>()), scheduleLookup ? Times.Once() : Times.Never());
        harness.Storage.VerifyNoOtherCalls();
    }

    private sealed class Harness
    {
        public Harness(ReportEntryApiModel entry, ReportScheduleApiModel schedule)
        {
            ReportClient
                .Setup(client => client.GetEntryByIdAsync(EntryId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new LinkApiResponse<ReportEntryApiModel>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = entry
                });
            ReportClient
                .Setup(client => client.GetScheduleAsync(
                    ScheduleId, It.IsAny<CancellationToken>(), It.IsAny<bool>()))
                .ReturnsAsync(new LinkApiResponse<ReportScheduleApiModel>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = schedule
                });

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddControllers();
            Services = services.BuildServiceProvider();

            Controller = new SubmissionController(
                NullLogger<SubmissionController>.Instance,
                Options.Create(new SubmissionServiceConfig()),
                new PathNamingService(Options.Create(new SubmissionServiceConfig()), NullLogger<PathNamingService>.Instance),
                ReportClient.Object,
                Storage.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext { RequestServices = Services }
                }
            };
        }

        public IServiceProvider Services { get; }
        public SubmissionController Controller { get; }
        public Mock<IReportServiceClient> ReportClient { get; } = new();
        public Mock<IStorageService> Storage { get; } = new();
    }
}

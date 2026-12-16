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
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Submission;

[Trait("Category", "UnitTests")]
public class SubmissionControllerEntryDownloadTests
{
    private const string EntryId = "44444444-4444-4444-4444-444444444444";
    private const string ScheduleId = "55555555-5555-5555-5555-555555555555";

    [Fact]
    public async Task DownloadReportEntryFiles_WritesEntryArtifactsToZipAttachment()
    {
        var harness = new Harness(
            new ReportEntryApiModel
            {
                Id = Guid.Parse(EntryId),
                PatientId = "patient-1",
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
        Assert.IsType<ProblemDetails>(objectResult.Value);
        harness.Storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DownloadReportEntryFiles_NoArtifacts_ReturnsNotFound()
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
                PayloadRootUri = "https://storage.example/container/report"
            });

        var result = await harness.Controller.DownloadReportEntryFiles(EntryId);

        var objectResult = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
        harness.Storage.VerifyNoOtherCalls();
    }

    private sealed class Harness
    {
        public Harness(ReportEntryApiModel entry, ReportScheduleApiModel schedule)
        {
            var reportClient = new Mock<IReportServiceClient>();
            reportClient
                .Setup(client => client.GetEntryByIdAsync(EntryId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new LinkApiResponse<ReportEntryApiModel>
                {
                    StatusCode = StatusCodes.Status200OK,
                    Body = entry
                });
            reportClient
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
                reportClient.Object,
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
        public Mock<IStorageService> Storage { get; } = new();
    }
}

using System.Net;
using System.Text;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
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
    [InlineData(",\"retentionStatus\":\"None\"")]
    [InlineData("")]
    public async Task DownloadReport_ClinicalDataAvailable_IsNotRefused(string retentionStatusJson)
    {
        var harness = new Harness(
            $"{{\"id\":\"{ReportId}\",\"payloadRootUri\":\"root\",\"reportTypes\":[\"ACH\"]{retentionStatusJson}}}");
        harness.Storage.Setup(s => s.HasInternalClient()).Returns(true);

        var result = await harness.Controller.DownloadReport("facility-1", ReportId);

        // The ZIP result, which writes the archive when the response is executed.
        Assert.IsNotType<ObjectResult>(result);
        harness.Storage.Verify(s => s.HasInternalClient(), Times.Once);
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
        public Harness(string scheduleJson)
        {
            var config = Options.Create(new SubmissionServiceConfig());
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddControllers();

            Controller = new SubmissionController(
                NullLogger<SubmissionController>.Instance,
                config,
                new PathNamingService(config, NullLogger<PathNamingService>.Instance),
                Options.Create(new BackendAuthenticationServiceExtension.LinkBearerServiceOptions { AllowAnonymous = true }),
                Options.Create(new LinkTokenServiceSettings()),
                new Mock<ICreateSystemToken>().Object,
                new StubHttpClientFactory(scheduleJson),
                Options.Create(new ServiceRegistry { ReportServiceUrl = "http://report/" }),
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

    private sealed class StubHttpClientFactory(string scheduleJson) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new StubHandler(scheduleJson));
    }

    private sealed class StubHandler(string scheduleJson) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(scheduleJson, Encoding.UTF8, "application/json")
            });
    }
}

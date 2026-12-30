using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Controllers;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class ReportScheduleControllerRestoreTests
{
    [Fact]
    public async Task Restore_WhenManagerSucceeds_ReturnsNoContent()
    {
        var id = Guid.NewGuid();
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.RestoreByReportTrackingIdAsync(id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask)
            .Verifiable();

        var result = await CreateController(manager).Restore(id.ToString());

        Assert.IsType<NoContentResult>(result);
        manager.Verify();
    }

    // The two reasons the manager refuses a restore: the report was deleted mid flight, or it has no report
    // status to decide by. Both are a conflict, not a server error.
    [Theory]
    [InlineData(ReportStatusRules.RestoreBlockedDetail, "Pending")]
    [InlineData(ReportStatusRules.RestoreBlockedDetail, "Canceled")]
    [InlineData(ReportStatusRules.RestoreNoStatusDetail, "not recorded")]
    public async Task Restore_NonRestorableStatus_Returns409Problem(string reason, string status)
    {
        var id = Guid.NewGuid();
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.RestoreByReportTrackingIdAsync(id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(
                $"{reason} Report schedule '{id}' is {status}."));

        var result = await CreateController(manager).Restore(id.ToString());

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Contains(reason, problem.Detail);
        Assert.Contains(status.ToString(), problem.Detail);
    }

    [Fact]
    public async Task Restore_MissingSchedule_Returns404()
    {
        var id = Guid.NewGuid();
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.RestoreByReportTrackingIdAsync(id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException($"Soft-deleted report schedule with ID '{id}' not found."));

        var result = await CreateController(manager).Restore(id.ToString());

        Assert.IsType<NotFoundObjectResult>(result);
    }

    private static ReportScheduleController CreateController(Mock<IReportScheduledManager> manager) =>
        new(
            Mock.Of<ILogger<ReportScheduleController>>(),
            Mock.Of<IDatabase>(),
            manager.Object,
            ManifestProducerMocks.Create().Object,
            StuckReportSettings.FromConfiguration(new ConfigurationBuilder().Build()),
            TimeProvider.System)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
}

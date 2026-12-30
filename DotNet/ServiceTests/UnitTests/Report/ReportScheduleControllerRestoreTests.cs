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

    // LEGLINK-1236: a facility delete is refused while one of its reports is in progress or has no report
    // status. That is a conflict with a reason the caller can show, not a server error.
    [Fact]
    public async Task SetReportsDeletedStatusForFacility_WhenRefused_Returns409ProblemWithTheReason()
    {
        const string reason = "The facility's reports cannot be deleted because 2 report(s) are currently in progress.";
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.UpdateReportsDeletedStatusForFacility("fac-1", true, It.IsAny<CancellationToken>(), false))
            .ThrowsAsync(new FacilityReportsDeleteRefusedException(reason));

        var result = await CreateController(manager).SetReportsDeletedStatusForFacility("fac-1", deleted: true);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, objectResult.StatusCode);
        Assert.Equal(reason, Assert.IsType<ProblemDetails>(objectResult.Value).Detail);
    }

    // Any other failure, such as an end-of-period job that could not be removed, is not a refusal.
    [Fact]
    public async Task SetReportsDeletedStatusForFacility_OtherFailure_IsNotTurnedIntoAConflict()
    {
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.UpdateReportsDeletedStatusForFacility("fac-1", true, It.IsAny<CancellationToken>(), false))
            .ThrowsAsync(new InvalidOperationException("Failed to delete Quartz jobs for 1 report schedule(s) for facility fac-1."));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateController(manager).SetReportsDeletedStatusForFacility("fac-1", deleted: true));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task SetReportsDeletedStatusForFacility_PassesDeletedAndAllowInProgressToTheManager(bool deleted, bool allowInProgress)
    {
        var manager = new Mock<IReportScheduledManager>();
        manager
            .Setup(m => m.UpdateReportsDeletedStatusForFacility("fac-1", deleted, It.IsAny<CancellationToken>(), allowInProgress))
            .Returns(Task.CompletedTask)
            .Verifiable();

        var result = await CreateController(manager).SetReportsDeletedStatusForFacility("fac-1", deleted, allowInProgress);

        Assert.IsType<NoContentResult>(result);
        manager.Verify();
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

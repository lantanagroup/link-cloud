using LantanaGroup.Link.DataAcquisition.Controllers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.QueryLog;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Requests;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Domain;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Http;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.AspNetCore.Mvc;
using System.Reflection;
using Moq;
using Moq.AutoMock;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DataAcquisition.Controllers;

[Trait("Category", "UnitTests")]
public class LogControllerTests
{
    private static LogController CreateController(AutoMocker mocker) =>
        mocker.CreateInstance<LogController>();

    // ==================== Search ====================

    [Fact]
    public async Task Search_NullParameters_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.Search(null);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Search_InvalidSortBy_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.Search(new LogSearchParameters { SortBy = "InvalidField" });

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task Search_ValidParameters_ReturnsOkWithPagedResults()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.SearchQueryLogSummaryAsync(It.IsAny<SearchDataAcquisitionLogRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QueryLogSummaryModelResponse());

        var controller = CreateController(mocker);

        var result = await controller.Search(new LogSearchParameters
        {
            FacilityId = "Facility1",
            PageNumber = 1,
            PageSize = 10,
            SortBy = "FacilityId",
            SortOrder = SortOrder.Ascending
        });

        Assert.IsType<OkObjectResult>(result.Result);
    }

    // ==================== GetLogEntryById ====================

    [Fact]
    public async Task GetLogEntryById_DefaultId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.GetLogEntryById(0, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task GetLogEntryById_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DataAcquisitionLogModel?)null);

        var controller = CreateController(mocker);

        var result = await controller.GetLogEntryById(999, CancellationToken.None);

        Assert.IsType<NotFoundResult>(result.Result);
    }

    [Fact]
    public async Task GetLogEntryById_ExistingId_ReturnsOkWithLog()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DataAcquisitionLogModel { Id = 5, FacilityId = "Facility1" });

        var controller = CreateController(mocker);

        var result = await controller.GetLogEntryById(5, CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result.Result);
        Assert.IsAssignableFrom<DataAcquisitionLogModel>(okResult.Value);
    }

    // ==================== UpdateLogEntry ====================

    [Fact]
    public async Task UpdateLogEntry_InvalidId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.UpdateLogEntry(string.Empty, new UpdateDataAcquisitionLogModel { Id = 0 }, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task UpdateLogEntry_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.UpdateAsync(It.IsAny<UpdateDataAcquisitionLogModel>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DataAcquisitionLogNotFoundException("Data acquisition log with ID 999 not found."));

        var controller = CreateController(mocker);

        var result = await controller.UpdateLogEntry("999", new UpdateDataAcquisitionLogModel { Id = 999 }, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(404, objectResult.StatusCode);
    }

    // ==================== DeleteLogEntry ====================

    [Fact]
    public async Task DeleteLogEntry_InvalidId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.DeleteLogEntry(0, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task DeleteLogEntry_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.DeleteAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("No log found for id: 999"));

        var controller = CreateController(mocker);

        var result = await controller.DeleteLogEntry(999, CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(404, objectResult.StatusCode);
    }

    [Fact]
    public async Task DeleteLogEntry_ExistingId_ReturnsNoContent()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.DeleteAsync(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var controller = CreateController(mocker);

        var result = await controller.DeleteLogEntry(5, CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
    }

    // ==================== Process ====================

    [Fact]
    public async Task Process_InvalidId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.Process(0);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Process_NonExistingId_ReturnsNotFound()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogService>()
            .Setup(s => s.StartRetrievalProcess(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DataAcquisitionLogNotFoundException("Not found"));

        var controller = CreateController(mocker);

        var result = await controller.Process(999);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(404, objectResult.StatusCode);
    }

    [Fact]
    public async Task Process_ExistingId_ReturnsAccepted()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogService>()
            .Setup(s => s.StartRetrievalProcess(It.IsAny<long>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var controller = CreateController(mocker);

        var result = await controller.Process(5);

        Assert.IsType<AcceptedResult>(result);
    }

    // ==================== CancelBulk ====================

    [Fact]
    public async Task CancelBulk_NullIds_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(null);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task CancelBulk_EmptyIds_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(new List<long>());

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task CancelBulk_NegativeMinAgeHours_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(new List<long> { 1 }, minAgeHours: -1);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task CancelBulk_AllEligible_ReturnsAcceptedWithCount()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.CancelBulkAsync(It.IsAny<IEnumerable<long>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(new List<long> { 1 }, minAgeHours: 24);

        var accepted = Assert.IsType<AcceptedResult>(result);
        var value = accepted.Value!;
        var requested = (int)value.GetType().GetProperty("requested")!.GetValue(value)!;
        var cancelled = (int)value.GetType().GetProperty("cancelled")!.GetValue(value)!;
        Assert.Equal(1, requested);
        Assert.Equal(1, cancelled);
    }

    [Fact]
    public async Task CancelBulk_PartialEligible_ReturnsAcceptedWithIneligibleCount()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.CancelBulkAsync(It.IsAny<IEnumerable<long>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(new List<long> { 1, 2, 3 }, minAgeHours: 24);

        var accepted = Assert.IsType<AcceptedResult>(result);
        var value = accepted.Value!;
        var ineligible = (int)value.GetType().GetProperty("ineligible")!.GetValue(value)!;
        var cancelled = (int)value.GetType().GetProperty("cancelled")!.GetValue(value)!;
        Assert.Equal(1, cancelled);
        Assert.Equal(2, ineligible);
    }

    [Fact]
    public async Task CancelBulk_NonExistingIds_ReturnsZeroCancelled()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.CancelBulkAsync(It.IsAny<IEnumerable<long>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        var controller = CreateController(mocker);

        var result = await controller.CancelBulk(new List<long> { 9999, 8888 }, minAgeHours: 24);

        var accepted = Assert.IsType<AcceptedResult>(result);
        var value = accepted.Value!;
        var cancelled = (int)value.GetType().GetProperty("cancelled")!.GetValue(value)!;
        Assert.Equal(0, cancelled);
    }

    // ==================== PurgeResourceCache ====================

    [Fact]
    public void PurgeResourceCacheByFacility_Queued_ReturnsAccepted()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.RequestResourceCachePurgeByFacility("F1"))
            .Returns(true);

        var result = CreateController(mocker).PurgeResourceCacheByFacility("F1");

        Assert.IsType<AcceptedResult>(result);
    }

    [Fact]
    public void PurgeResourceCacheByFacility_NotQueued_Returns503()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.RequestResourceCachePurgeByFacility(It.IsAny<string>()))
            .Returns(false);

        var result = CreateController(mocker).PurgeResourceCacheByFacility("F1");

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(503, problem.StatusCode);
    }

    [Fact]
    public void PurgeResourceCacheByFacility_BlankFacility_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();

        var result = CreateController(mocker).PurgeResourceCacheByFacility(" ");

        Assert.IsType<BadRequestObjectResult>(result);
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Verify(m => m.RequestResourceCachePurgeByFacility(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void PurgeResourceCacheByFacility_SymbolsThatSanitizeAway_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();

        var result = CreateController(mocker).PurgeResourceCacheByFacility("!!!");

        Assert.IsType<BadRequestObjectResult>(result);
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Verify(m => m.RequestResourceCachePurgeByFacility(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void PurgeResourceCachePosts_ValidateAntiforgeryOrBearer()
    {
        Assert.NotNull(typeof(LogController).GetMethod(nameof(LogController.PurgeResourceCacheByFacility))!
            .GetCustomAttribute<ValidateAntiForgeryOrBearerTokenAttribute>());
        Assert.NotNull(typeof(LogController).GetMethod(nameof(LogController.PurgeResourceCacheByReportTrackingId))!
            .GetCustomAttribute<ValidateAntiForgeryOrBearerTokenAttribute>());
    }

    [Fact]
    public void PurgeResourceCacheByReportTrackingId_Queued_ReturnsAccepted()
    {
        var reportTrackingId = Guid.NewGuid().ToString();
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.RequestResourceCachePurgeByReportTrackingId(reportTrackingId))
            .Returns(true);

        var result = CreateController(mocker).PurgeResourceCacheByReportTrackingId(reportTrackingId);

        Assert.IsType<AcceptedResult>(result);
    }

    [Fact]
    public void PurgeResourceCacheByReportTrackingId_NotQueued_Returns503()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.RequestResourceCachePurgeByReportTrackingId(It.IsAny<string>()))
            .Returns(false);

        var result = CreateController(mocker).PurgeResourceCacheByReportTrackingId(Guid.NewGuid().ToString());

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(503, problem.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public void PurgeResourceCacheByReportTrackingId_NotAGuid_ReturnsBadRequest(string reportTrackingId)
    {
        var mocker = new AutoMocker();

        var result = CreateController(mocker).PurgeResourceCacheByReportTrackingId(reportTrackingId);

        Assert.IsType<BadRequestObjectResult>(result);
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Verify(m => m.RequestResourceCachePurgeByReportTrackingId(It.IsAny<string>()), Times.Never);
    }

    // ==================== CancelByFilter ====================

    [Fact]
    public async Task CancelByFilter_NullParameters_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.CancelByFilter(null);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task CancelByFilter_NoFilterCriteria_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.CancelByFilter(new LogSearchParameters());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("At least one filter criteria must be provided.", badRequest.Value);
    }

    [Fact]
    public async Task CancelByFilter_WithFilter_ReturnsAcceptedWithCounts()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.CancelByFilterAsync(It.IsAny<SearchDataAcquisitionLogRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((requested: 4, cancelled: 2));

        var controller = CreateController(mocker);

        var result = await controller.CancelByFilter(new LogSearchParameters { FacilityId = "Facility1" }, minAgeHours: 24);

        var accepted = Assert.IsType<AcceptedResult>(result);
        var value = accepted.Value!;
        var requested = (int)value.GetType().GetProperty("requested")!.GetValue(value)!;
        var cancelled = (int)value.GetType().GetProperty("cancelled")!.GetValue(value)!;
        var ineligible = (int)value.GetType().GetProperty("ineligible")!.GetValue(value)!;
        Assert.Equal(4, requested);
        Assert.Equal(2, cancelled);
        Assert.Equal(2, ineligible);
    }

    [Fact]
    public async Task CancelByFilter_NoMatchingLogs_ReturnsZeroCancelled()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogManager>()
            .Setup(m => m.CancelByFilterAsync(It.IsAny<SearchDataAcquisitionLogRequest>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((requested: 0, cancelled: 0));

        var controller = CreateController(mocker);

        var result = await controller.CancelByFilter(new LogSearchParameters { FacilityId = "NonExisting" }, minAgeHours: 24);

        var accepted = Assert.IsType<AcceptedResult>(result);
        var value = accepted.Value!;
        var requested = (int)value.GetType().GetProperty("requested")!.GetValue(value)!;
        var cancelled = (int)value.GetType().GetProperty("cancelled")!.GetValue(value)!;
        Assert.Equal(0, requested);
        Assert.Equal(0, cancelled);
    }

    // ==================== ProcessByFilter ====================

    [Fact]
    public async Task ProcessByFilter_NoFilter_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.ProcessByFilter(new LogSearchParameters());

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        Assert.Equal("At least one filter criteria must be provided.", badRequest.Value);
    }

    [Fact]
    public async Task ProcessByFilter_NullParameters_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.ProcessByFilter(null!);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task ProcessByFilter_WithFilter_ReturnsAccepted()
    {
        var mocker = new AutoMocker();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.SearchAsync(It.IsAny<SearchDataAcquisitionLogRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedConfigModel<DataAcquisitionLogSummaryModel>(new List<DataAcquisitionLogSummaryModel>(), new PaginationMetadata(1, 10, 0)));

        var controller = CreateController(mocker);

        var result = await controller.ProcessByFilter(new LogSearchParameters { FacilityId = "Facility1" });

        Assert.IsType<AcceptedResult>(result);
    }

    [Fact]
    public async Task GetAcquiredResourceCountsByPatient_ReturnsGroupedCounts()
    {
        var mocker = new AutoMocker();
        var reportId = Guid.NewGuid().ToString();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetAcquiredResourceCountsByPatientTypeAsync(reportId, "facility-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new AcquiredResourceCountByPatient("patient-1", "Observation", 129),
                new AcquiredResourceCountByPatient("patient-1", "Encounter", 8)
            ]);

        var controller = CreateController(mocker);

        var result = await controller.GetAcquiredResourceCountsByPatient(reportId, "facility-1");

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var rows = Assert.IsType<List<AcquiredResourceCountByPatientApiModel>>(ok.Value);
        Assert.Equal(2, rows.Count);
        Assert.Equal(129, rows[0].Count);
        Assert.Equal("Observation", rows[0].ResourceType);
    }

    [Fact]
    public async Task GetAcquiredResourceCountsByPatient_InvalidReportId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.GetAcquiredResourceCountsByPatient("not-a-guid", null);

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task GetAcquiredResourceCountsByPatient_QueryThrows_ReturnsProblemWithoutExceptionDetail()
    {
        var mocker = new AutoMocker();
        var reportId = Guid.NewGuid().ToString();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetAcquiredResourceCountsByPatientTypeAsync(reportId, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("secret-schema-detail"));

        var controller = CreateController(mocker);

        var result = await controller.GetAcquiredResourceCountsByPatient(reportId, null);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(500, problem.StatusCode);
        var body = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.DoesNotContain("secret-schema-detail", body.Detail ?? string.Empty);
    }

    [Fact]
    public async Task GetCompletedAcquisition_EmptyReportId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.GetCompletedAcquisition("  ");

        Assert.IsType<BadRequestObjectResult>(result.Result);
    }

    [Fact]
    public async Task GetCompletedAcquisition_InvalidReportId_ReturnsBadRequest()
    {
        var mocker = new AutoMocker();
        var controller = CreateController(mocker);

        var result = await controller.GetCompletedAcquisition("not-a-guid");

        Assert.IsType<BadRequestObjectResult>(result.Result);
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Verify(q => q.GetCompletedAcquisitionByReportAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCompletedAcquisition_ReturnsDatesAndTotal()
    {
        var mocker = new AutoMocker();
        var reportId = Guid.NewGuid();
        var earliest = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var latest = new DateTime(2025, 1, 9, 10, 11, 12, DateTimeKind.Utc);
        using var cts = new CancellationTokenSource();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetCompletedAcquisitionByReportAsync(reportId.ToString(), cts.Token))
            .ReturnsAsync(new CompletedAcquisition
            {
                EarliestExecutionDate = earliest,
                LatestExecutionDate = latest,
                TotalResourcesAcquired = 9
            });

        var controller = CreateController(mocker);
        var result = await controller.GetCompletedAcquisition(reportId.ToString(), cts.Token);

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var body = Assert.IsType<DataAcquisitionCompletedAcquisitionApiModel>(ok.Value);
        Assert.Equal(reportId.ToString(), body.ReportId);
        Assert.Equal(earliest, body.EarliestExecutionDate);
        Assert.Equal(latest, body.LatestExecutionDate);
        Assert.Equal(9, body.TotalResourcesAcquired);
    }

    [Fact]
    public async Task GetCompletedAcquisition_QueryThrows_ReturnsProblemWithoutExceptionDetail()
    {
        var mocker = new AutoMocker();
        var reportId = Guid.NewGuid().ToString();
        mocker.GetMock<IDataAcquisitionLogQueries>()
            .Setup(q => q.GetCompletedAcquisitionByReportAsync(reportId, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("secret-schema-detail"));

        var controller = CreateController(mocker);
        var result = await controller.GetCompletedAcquisition(reportId);

        var problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(500, problem.StatusCode);
        var body = Assert.IsType<ProblemDetails>(problem.Value);
        Assert.DoesNotContain("secret-schema-detail", body.Detail ?? string.Empty);
    }
}

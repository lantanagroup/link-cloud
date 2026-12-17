using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DataAcquisition.Services;

[Trait("Category", "UnitTests")]
public class ResourceCachePurgeServiceTests : IDisposable
{
    private readonly DataAcquisitionDbContext _dbContext;
    private readonly Mock<IResourceCache> _resourceCache = new();
    private readonly Mock<ILogger<ResourceCachePurgeService>> _logger = new();
    private readonly List<List<string>> _deleteCalls = [];
    private readonly object _gate = new();

    public ResourceCachePurgeServiceTests()
    {
        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseInMemoryDatabase($"ResourceCachePurgeServiceTests_{Guid.NewGuid():N}")
            .Options;
        _dbContext = new DataAcquisitionDbContext(options);

        _resourceCache
            .Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns<List<string>, CancellationToken>((keys, _) =>
            {
                lock (_gate)
                {
                    _deleteCalls.Add(keys.ToList());
                }

                return Task.CompletedTask;
            });
    }

    public void Dispose() => _dbContext.Dispose();

    private ResourceCachePurgeService CreateService() => new(_dbContext, _resourceCache.Object, _logger.Object);

    private List<string> DeletedKeys
    {
        get
        {
            lock (_gate)
            {
                return _deleteCalls.SelectMany(c => c).ToList();
            }
        }
    }

    private async Task AddLogAsync(
        string facilityId,
        string? correlationId,
        Guid? reportTrackingId,
        bool isDeleted,
        params string[] resourceIds)
    {
        _dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
        {
            FacilityId = facilityId,
            CorrelationId = correlationId,
            ReportTrackingId = reportTrackingId,
            IsDeleted = isDeleted,
            ResourceIds = resourceIds.Select(id => new DataAcquisitionLogResourceId { ResourceId = id }).ToList()
        });
        await _dbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task PurgeAsync_Report_DeletesCorrelationKeyAndEveryResourceTypeKeyOnce()
    {
        var report = Guid.NewGuid();
        var otherReport = Guid.NewGuid();
        // c1 is spread over several logs that repeat resource types, as an INITIAL and a SUPPLEMENTAL pass do.
        await AddLogAsync("F1", "c1", report, true, "Encounter/e1", "Observation/o1");
        await AddLogAsync("F1", "c1", report, true, "Observation/o2", "Patient/p1");
        await AddLogAsync("F1", "c1", report, true);
        await AddLogAsync("F1", "c2", report, true, "Condition/x");
        await AddLogAsync("F1", "other", otherReport, false, "Encounter/z");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        var expected = new[] { "c1", "c1:Encounter", "c1:Observation", "c1:Patient", "c2", "c2:Condition" };
        Assert.Equal(expected.OrderBy(k => k), DeletedKeys.OrderBy(k => k));
        Assert.Equal(new ResourceCachePurgeResult(2, 2, 0, 6, 0), result);
    }

    [Fact]
    public async Task PurgeAsync_Report_KeepsCorrelationStillUsedByALiveLog()
    {
        var report = Guid.NewGuid();
        var otherReport = Guid.NewGuid();
        await AddLogAsync("F1", "shared", report, true, "Encounter/e1");
        await AddLogAsync("F1", "shared", otherReport, false, "Encounter/e1");
        await AddLogAsync("F1", "own", report, true, "Encounter/e2");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["own", "own:Encounter"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(2, result.CorrelationsExamined);
        Assert.Equal(1, result.CorrelationsPurged);
        Assert.Equal(1, result.CorrelationsInUse);
    }

    [Fact]
    public async Task PurgeAsync_Report_PurgesAgainAfterAnEarlierPurgeFailed()
    {
        // Logs are already soft-deleted, as they are when a soft delete is run a second time.
        var report = Guid.NewGuid();
        await AddLogAsync("F1", "c1", report, true, "Encounter/e1");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["c1", "c1:Encounter"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(1, result.CorrelationsPurged);
    }

    [Fact]
    public async Task PurgeAsync_Facility_PurgesOnlyThatFacility()
    {
        await AddLogAsync("F1", "a", Guid.NewGuid(), true, "Encounter/e1");
        await AddLogAsync("F1", "b", null, true, "Location/l1");
        await AddLogAsync("F2", "c", Guid.NewGuid(), true, "Encounter/e2");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForFacility("F1"));

        Assert.Equal(["a", "a:Encounter", "b", "b:Location"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(2, result.CorrelationsPurged);
    }

    [Fact]
    public async Task PurgeAsync_IgnoresBlankCorrelationIdsAndResourceIdsWithoutAType()
    {
        var report = Guid.NewGuid();
        await AddLogAsync("F1", null, report, true, "Encounter/e1");
        await AddLogAsync("F1", "", report, true, "Encounter/e2");
        await AddLogAsync("F1", "  ", report, true, "Encounter/e3");
        await AddLogAsync("F1", "c1", report, true, "NoSlash", "/leading", "Encounter/e4");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["c1", "c1:Encounter"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(1, result.CorrelationsExamined);
    }

    [Fact]
    public async Task PurgeAsync_NothingToPurge_DoesNotTouchTheCache()
    {
        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(Guid.NewGuid()));

        Assert.Equal(new ResourceCachePurgeResult(0, 0, 0, 0, 0), result);
        _resourceCache.Verify(
            c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PurgeAsync_ManyCorrelations_PagesThroughAllOfThemAndBatchesTheDeletes()
    {
        var report = Guid.NewGuid();
        const int correlations = ResourceCachePurgeService.CorrelationPageSize * 2 + 105;
        for (var i = 0; i < correlations; i++)
        {
            _dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
            {
                FacilityId = "F1",
                CorrelationId = $"corr-{i:D5}",
                ReportTrackingId = report,
                IsDeleted = true,
                ResourceIds = [new DataAcquisitionLogResourceId { ResourceId = $"Encounter/e{i}" }]
            });
        }

        await _dbContext.SaveChangesAsync();

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        var deleted = DeletedKeys;
        Assert.Equal(correlations * 2, deleted.Count);
        Assert.Equal(deleted.Count, deleted.Distinct().Count());
        Assert.All(_deleteCalls, call => Assert.InRange(call.Count, 1, ResourceCachePurgeService.KeyBatchSize));
        Assert.Equal(correlations, result.CorrelationsExamined);
        Assert.Equal(correlations, result.CorrelationsPurged);
        Assert.Equal(correlations * 2, result.KeysDeleted);
    }

    [Fact]
    public async Task PurgeAsync_CacheDeleteFails_LogsTheFailureAndDoesNotThrow()
    {
        var report = Guid.NewGuid();
        // 60 correlations with one type each is 120 keys: two batches.
        for (var i = 0; i < 60; i++)
        {
            await AddLogAsync("F1", $"corr-{i:D3}", report, true, "Encounter/e");
        }

        var calls = 0;
        _resourceCache
            .Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns(() => Interlocked.Increment(ref calls) == 1
                ? Task.FromException(new InvalidOperationException("cache unavailable"))
                : Task.CompletedTask);

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        _resourceCache.Verify(
            c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
        Assert.Equal(1, result.FailedBatches);
        Assert.Equal(60, result.CorrelationsPurged);
        Assert.InRange(result.KeysDeleted, 20, 100);
        _logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.Is<Exception>(e => e is InvalidOperationException),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Fact]
    public async Task PurgeAsync_Cancelled_ThrowsWithoutTouchingTheCache()
    {
        var report = Guid.NewGuid();
        await AddLogAsync("F1", "c1", report, true, "Encounter/e1");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report), cts.Token));

        _resourceCache.Verify(
            c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task PurgeAsync_BlankId_ThrowsArgumentException(string id)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService().PurgeAsync(new ResourceCachePurgeRequest(ResourceCachePurgeScope.Facility, id)));
    }

    [Fact]
    public async Task PurgeAsync_ReportIdThatIsNotAGuid_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService().PurgeAsync(new ResourceCachePurgeRequest(ResourceCachePurgeScope.Report, "not-a-guid")));
    }
}

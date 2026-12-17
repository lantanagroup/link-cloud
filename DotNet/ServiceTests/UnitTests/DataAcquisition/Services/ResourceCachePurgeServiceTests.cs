using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Medallion.Threading;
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
    private readonly Mock<IDistributedSemaphoreProvider> _semaphores = new();
    private readonly List<string> _lockedCorrelations = [];
    private readonly List<List<string>> _deleteCalls = [];
    private readonly object _gate = new();

    /// <summary>Correlations whose lock cannot be taken, as when their logs are being written.</summary>
    private readonly HashSet<string> _busyCorrelations = [];

    private readonly List<TimeSpan> _acquireTimeouts = [];

    /// <summary>Runs when a correlation's lock is taken, before it is granted.</summary>
    private Action<string>? _onLock;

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

        _semaphores
            .Setup(p => p.CreateSemaphore(It.IsAny<string>(), It.IsAny<int>()))
            .Returns<string, int>((name, _) =>
            {
                var semaphore = new Mock<IDistributedSemaphore>();
                semaphore
                    .Setup(s => s.TryAcquireAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
                    .Returns<TimeSpan, CancellationToken>((timeout, _) =>
                    {
                        _acquireTimeouts.Add(timeout);
                        var correlationId = name[ResourceCacheCorrelationLock.Name("").Length..];
                        _lockedCorrelations.Add(correlationId);
                        _onLock?.Invoke(correlationId);
                        return new ValueTask<IDistributedSynchronizationHandle?>(
                            _busyCorrelations.Contains(correlationId) ? null : new Mock<IDistributedSynchronizationHandle>().Object);
                    });
                return semaphore.Object;
            });
    }

    public void Dispose() => _dbContext.Dispose();

    private ResourceCachePurgeService CreateService() => new(_dbContext, _resourceCache.Object, _semaphores.Object, _logger.Object);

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

    [Fact]
    public async Task PurgeAsync_FindsTheKeysOfAnAcquisitionThatFailedBeforeSavingItsResourceIds()
    {
        // A page was cached, then a later page failed: no resource ids or counts were saved, only the cached type.
        var report = Guid.NewGuid();
        var log = new DataAcquisitionLog { FacilityId = "F1", CorrelationId = "c1", ReportTrackingId = report, IsDeleted = true };
        _dbContext.DataAcquisitionLogCachedResourceTypes.Add(
            new DataAcquisitionLogCachedResourceType { DataAcquisitionLog = log, ResourceType = "Observation" });
        await _dbContext.SaveChangesAsync();

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["c1", "c1:Observation"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(1, result.CorrelationsPurged);
    }

    [Fact]
    public async Task PurgeAsync_ReadsStoredTypeCountsAndScansResourceIdsOnlyForLogsWithoutThem()
    {
        var report = Guid.NewGuid();

        // Saved with counts: the types come from the counts, so its resource ids are not read at all. They name a
        // type that is not counted to prove it.
        var counted = new DataAcquisitionLog
        {
            FacilityId = "F1", CorrelationId = "c1", ReportTrackingId = report, IsDeleted = true,
            ResourceIds = [new DataAcquisitionLogResourceId { ResourceId = "NotCounted/x1" }]
        };
        _dbContext.DataAcquisitionLogResourceTypeCounts.Add(
            new DataAcquisitionLogResourceTypeCount { DataAcquisitionLog = counted, ResourceType = "Encounter", Count = 1 });

        // Saved before counts were stored: only its resource ids say what it cached.
        var legacy = new DataAcquisitionLog
        {
            FacilityId = "F1", CorrelationId = "c2", ReportTrackingId = report, IsDeleted = true,
            ResourceIds = [new DataAcquisitionLogResourceId { ResourceId = "Condition/y1" }]
        };

        _dbContext.DataAcquisitionLogs.AddRange(counted, legacy);
        await _dbContext.SaveChangesAsync();

        await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["c1", "c1:Encounter", "c2", "c2:Condition"], DeletedKeys.OrderBy(k => k));
    }

    [Fact]
    public async Task PurgeAsync_TakesEachCorrelationsLockBeforeDeleting()
    {
        var report = Guid.NewGuid();
        await AddLogAsync("F1", "c2", report, true, "Encounter/e2");
        await AddLogAsync("F1", "c1", report, true, "Encounter/e1");

        await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        // In a fixed order, so two purges never wait on each other.
        Assert.Equal(["c1", "c2"], _lockedCorrelations);
        _semaphores.Verify(
            p => p.CreateSemaphore(ResourceCacheCorrelationLock.Name("c1"), 1),
            Times.Once);
    }

    [Fact]
    public async Task PurgeAsync_ALogAppearsAfterTheFirstCheck_KeepsTheCorrelation()
    {
        // The lock is taken after the page-wide liveness check. A report's log created in between, which log
        // creation does under this same lock, must still keep the correlation's cache.
        var report = Guid.NewGuid();
        await AddLogAsync("F1", "racy", report, true, "Encounter/e1");
        await AddLogAsync("F1", "quiet", report, true, "Encounter/e2");

        _onLock = correlationId =>
        {
            if (correlationId == "racy")
            {
                _dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
                {
                    FacilityId = "F1", CorrelationId = "racy", ReportTrackingId = Guid.NewGuid(), IsDeleted = false
                });
                _dbContext.SaveChanges();
            }
        };

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["quiet", "quiet:Encounter"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(2, result.CorrelationsExamined);
        Assert.Equal(1, result.CorrelationsPurged);
        Assert.Equal(1, result.CorrelationsInUse);
    }

    [Fact]
    public async Task PurgeAsync_CorrelationLockNotFree_LeavesItForTheNextPurge()
    {
        var report = Guid.NewGuid();
        await AddLogAsync("F1", "busy", report, true, "Encounter/e1");
        await AddLogAsync("F1", "free", report, true, "Encounter/e2");
        _busyCorrelations.Add("busy");

        var result = await CreateService().PurgeAsync(ResourceCachePurgeRequest.ForReport(report));

        Assert.Equal(["free", "free:Encounter"], DeletedKeys.OrderBy(k => k));
        Assert.Equal(1, result.CorrelationsPurged);
        Assert.Equal(1, result.CorrelationsInUse);
        Assert.NotEmpty(_acquireTimeouts);
        Assert.All(_acquireTimeouts, timeout => Assert.Equal(TimeSpan.Zero, timeout));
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

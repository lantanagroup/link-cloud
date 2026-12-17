using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.Shared.Application.Interfaces;
using Medallion.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using ScheduledFrequency = LantanaGroup.Link.Shared.Application.Models.Frequency;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Managers;

/// <summary>
/// Soft delete, restore and the separately requested resource cache purge of acquisition logs, against SQL Server.
/// </summary>
/// <remarks>
/// The fixture's database is shared by every test, so each test seeds its own facility, report and correlation IDs
/// (see <see cref="Seeded.Correlation"/>) and asserts on exactly those keys.
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class DataAcquisitionLogManagerResourceCachePurgeTests
{
    private readonly DataAcquisitionIntegrationTestFixture _fixture;

    public DataAcquisitionLogManagerResourceCachePurgeTests(DataAcquisitionIntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static IDistributedSemaphoreProvider CreateSemaphoreProvider()
    {
        var handle = new Mock<IDistributedSynchronizationHandle>();
        var semaphore = new Mock<IDistributedSemaphore>();
        var provider = new Mock<IDistributedSemaphoreProvider>();
        semaphore
            .Setup(s => s.TryAcquireAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<IDistributedSynchronizationHandle?>(handle.Object));
        provider
            .Setup(p => p.CreateSemaphore(It.IsAny<string>(), It.IsAny<int>()))
            .Returns(semaphore.Object);
        return provider.Object;
    }

    private static DataAcquisitionLogManager CreateManager(
        IServiceScope scope,
        IResourceCachePurgeQueue? purgeQueue,
        ILogger<DataAcquisitionLogManager>? logger = null)
    {
        return new DataAcquisitionLogManager(
            logger ?? new Mock<ILogger<DataAcquisitionLogManager>>().Object,
            scope.ServiceProvider.GetRequiredService<IDatabase>(),
            scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>(),
            scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>(),
            CreateSemaphoreProvider(),
            scope.ServiceProvider.GetRequiredService<IAcquisitionStatusPublisher>(),
            resourceCachePurgeQueue: purgeQueue);
    }

    /// <summary>What a test seeded: its own facility and report, and correlation IDs that no other test shares.</summary>
    private sealed record Seeded(Guid ReportTrackingId, string FacilityId, string RunId)
    {
        /// <summary>The correlation ID seeded for <paramref name="name"/>, unique to this test.</summary>
        public string Correlation(string name) => $"{name}-{RunId}";
    }

    private static async Task<Seeded> SeedAsync(
        DataAcquisitionDbContext dbContext,
        bool isDeleted,
        params (string Name, string[] ResourceIds)[] logs)
    {
        var seeded = new Seeded(Guid.NewGuid(), $"Facility-{Guid.NewGuid():N}", Guid.NewGuid().ToString("N")[..12]);
        dbContext.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = seeded.ReportTrackingId,
            Frequency = ScheduledFrequency.Adhoc,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        foreach (var (name, resourceIds) in logs)
        {
            dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
            {
                FacilityId = seeded.FacilityId,
                CorrelationId = seeded.Correlation(name),
                ReportTrackingId = seeded.ReportTrackingId,
                IsDeleted = isDeleted,
                ResourceIds = resourceIds.Select(id => new DataAcquisitionLogResourceId { ResourceId = id }).ToList()
            });
        }

        await dbContext.SaveChangesAsync();
        return seeded;
    }

    private static void VerifyLogged(Mock<ILogger<DataAcquisitionLogManager>> logger, LogLevel level) =>
        logger.Verify(
            l => l.Log(
                level,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.AtLeastOnce);

    private static Mock<IResourceCache> CreateRecordingCache(List<string> deleted)
    {
        var cache = new Mock<IResourceCache>();
        cache.Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns<List<string>, CancellationToken>((keys, _) =>
            {
                lock (deleted)
                {
                    deleted.AddRange(keys);
                }

                return Task.CompletedTask;
            });
        return cache;
    }

    private static async Task<ResourceCachePurgeRequest> ReadQueuedRequestAsync(ResourceCachePurgeQueue queue)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await foreach (var queued in queue.ReadAllAsync(cts.Token))
        {
            return queued;
        }

        throw new InvalidOperationException("No purge was queued.");
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_SoftDeletesWithoutQueueingAPurgeOrTouchingTheCache()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var seeded = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]), ("c2", ["Patient/p1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        _fixture.ResourceCacheMock.Invocations.Clear();

        var updated = await CreateManager(scope, queue.Object).SoftDeleteByReportTrackingIdAsync(seeded.ReportTrackingId.ToString());

        Assert.Equal(2, updated);
        // The purge cannot be undone, so it waits for the caller to ask once the whole delete has succeeded.
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
        Assert.Empty(_fixture.ResourceCacheMock.Invocations);
    }

    [Fact]
    public async Task SoftDeleteByFacilityAsync_SoftDeletesWithoutQueueingAPurge()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var seeded = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();

        var updated = await CreateManager(scope, queue.Object).SoftDeleteByFacilityAsync(seeded.FacilityId);

        Assert.Equal(1, updated);
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
    }

    [Fact]
    public void RequestResourceCachePurgeByReportTrackingId_QueuesAPurgeForTheReport()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var reportTrackingId = Guid.NewGuid();
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(true);

        var queued = CreateManager(scope, queue.Object).RequestResourceCachePurgeByReportTrackingId(reportTrackingId.ToString());

        Assert.True(queued);
        queue.Verify(q => q.TryEnqueue(ResourceCachePurgeRequest.ForReport(reportTrackingId)), Times.Once);
    }

    [Fact]
    public void RequestResourceCachePurgeByFacility_QueuesAPurgeForTheFacility()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var facilityId = $"Facility-{Guid.NewGuid():N}";
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(true);

        var queued = CreateManager(scope, queue.Object).RequestResourceCachePurgeByFacility(facilityId);

        Assert.True(queued);
        queue.Verify(q => q.TryEnqueue(ResourceCachePurgeRequest.ForFacility(facilityId)), Times.Once);
    }

    [Fact]
    public void RequestResourceCachePurgeByReportTrackingId_QueueIsFull_ReturnsFalseAndWarns()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(false);
        var logger = new Mock<ILogger<DataAcquisitionLogManager>>();

        var queued = CreateManager(scope, queue.Object, logger.Object).RequestResourceCachePurgeByReportTrackingId(Guid.NewGuid().ToString());

        Assert.False(queued);
        VerifyLogged(logger, LogLevel.Warning);
    }

    [Fact]
    public void RequestResourceCachePurgeByReportTrackingId_QueueThrows_ReturnsFalseAndLogsTheError()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Throws(new InvalidOperationException("queue broken"));
        var logger = new Mock<ILogger<DataAcquisitionLogManager>>();

        var queued = CreateManager(scope, queue.Object, logger.Object).RequestResourceCachePurgeByReportTrackingId(Guid.NewGuid().ToString());

        Assert.False(queued);
        VerifyLogged(logger, LogLevel.Error);
    }

    [Fact]
    public void RequestResourceCachePurgeByFacility_WithoutAPurgeQueue_ReturnsFalse()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();

        Assert.False(CreateManager(scope, null).RequestResourceCachePurgeByFacility("F1"));
    }

    [Fact]
    public void RequestResourceCachePurgeByReportTrackingId_IdThatIsNotAGuid_Throws()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();

        Assert.Throws<ArgumentException>(
            () => CreateManager(scope, new ResourceCachePurgeQueue()).RequestResourceCachePurgeByReportTrackingId("not-a-guid"));
    }

    [Fact]
    public async Task RestoreByReportTrackingIdAsync_DoesNotQueueAPurgeOrTouchTheCache()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var seeded = await SeedAsync(dbContext, true, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        _fixture.ResourceCacheMock.Invocations.Clear();

        var restored = await CreateManager(scope, queue.Object).RestoreByReportTrackingIdAsync(seeded.ReportTrackingId.ToString());

        Assert.Equal(1, restored);
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
        Assert.Empty(_fixture.ResourceCacheMock.Invocations);
    }

    [Fact]
    public async Task RestoreByFacilityAsync_DoesNotQueueAPurge()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var seeded = await SeedAsync(dbContext, true, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();

        var restored = await CreateManager(scope, queue.Object).RestoreByFacilityAsync(seeded.FacilityId);

        Assert.Equal(1, restored);
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
    }

    [Fact]
    public async Task SoftDeleteThenRequestedPurge_DeletesEveryCorrelationAndResourceTypeKeyForTheReport()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        // c1 appears twice on purpose: one correlation spread over several logs, as an INITIAL and a SUPPLEMENTAL pass are.
        var seeded = await SeedAsync(dbContext, false,
            ("c1", ["Encounter/e1", "Observation/o1"]),
            ("c1", ["Observation/o2", "Patient/p1"]),
            ("c2", ["Condition/x"]));
        var queue = new ResourceCachePurgeQueue();
        var deleted = new List<string>();
        var cache = CreateRecordingCache(deleted);
        var manager = CreateManager(scope, queue);

        await manager.SoftDeleteByReportTrackingIdAsync(seeded.ReportTrackingId.ToString());
        Assert.True(manager.RequestResourceCachePurgeByReportTrackingId(seeded.ReportTrackingId.ToString()));

        var request = await ReadQueuedRequestAsync(queue);
        Assert.Equal(ResourceCachePurgeRequest.ForReport(seeded.ReportTrackingId), request);

        var purgeService = new ResourceCachePurgeService(
            dbContext, cache.Object, CreateSemaphoreProvider(), new Mock<ILogger<ResourceCachePurgeService>>().Object);
        var result = await purgeService.PurgeAsync(request);

        var c1 = seeded.Correlation("c1");
        var c2 = seeded.Correlation("c2");
        Assert.Equal(
            new[] { c1, $"{c1}:Encounter", $"{c1}:Observation", $"{c1}:Patient", c2, $"{c2}:Condition" }.OrderBy(k => k, StringComparer.Ordinal),
            deleted.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new ResourceCachePurgeResult(2, 2, 0, 6, 0), result);
    }

    [Fact]
    public async Task SoftDeleteThenRestoreThenPurge_DeletesNothing()
    {
        // The purge is requested after the soft delete, so a facility that was restored in between is live again.
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var seeded = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));
        var deleted = new List<string>();
        var manager = CreateManager(scope, new ResourceCachePurgeQueue());

        await manager.SoftDeleteByFacilityAsync(seeded.FacilityId);
        await manager.RestoreByFacilityAsync(seeded.FacilityId);

        var purgeService = new ResourceCachePurgeService(
            dbContext, CreateRecordingCache(deleted).Object, CreateSemaphoreProvider(), new Mock<ILogger<ResourceCachePurgeService>>().Object);
        var result = await purgeService.PurgeAsync(ResourceCachePurgeRequest.ForFacility(seeded.FacilityId));

        Assert.Empty(deleted);
        Assert.Equal(new ResourceCachePurgeResult(1, 0, 1, 0, 0), result);
    }

    [Fact]
    public async Task RecordCachedResourceTypesAsync_IsIdempotent_AndLetsAPurgeFindAnAcquisitionThatNeverSavedItsResourceIds()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        // A page was cached and a later page failed: the log has no resource ids and no counts.
        var seeded = await SeedAsync(dbContext, false, ("c1", []));
        var logId = await dbContext.DataAcquisitionLogs.AsNoTracking()
            .Where(l => l.ReportTrackingId == seeded.ReportTrackingId)
            .Select(l => l.Id)
            .SingleAsync();
        var manager = CreateManager(scope, new ResourceCachePurgeQueue());

        await manager.RecordCachedResourceTypesAsync(logId, ["Observation", "Encounter"]);
        await manager.RecordCachedResourceTypesAsync(logId, ["Observation"]);
        // A second manager, as a second worker has, records the same type again.
        await CreateManager(scope, new ResourceCachePurgeQueue()).RecordCachedResourceTypesAsync(logId, ["Observation"]);

        Assert.Equal(
            ["Encounter", "Observation"],
            await dbContext.DataAcquisitionLogCachedResourceTypes.AsNoTracking()
                .Where(t => t.DataAcquisitionLogId == logId)
                .Select(t => t.ResourceType)
                .OrderBy(t => t)
                .ToListAsync());

        await manager.SoftDeleteByReportTrackingIdAsync(seeded.ReportTrackingId.ToString());
        var deleted = new List<string>();
        var purgeService = new ResourceCachePurgeService(
            dbContext, CreateRecordingCache(deleted).Object, CreateSemaphoreProvider(), new Mock<ILogger<ResourceCachePurgeService>>().Object);
        await purgeService.PurgeAsync(ResourceCachePurgeRequest.ForReport(seeded.ReportTrackingId));

        var c1 = seeded.Correlation("c1");
        Assert.Equal(
            new[] { c1, $"{c1}:Encounter", $"{c1}:Observation" }.OrderBy(k => k, StringComparer.Ordinal),
            deleted.OrderBy(k => k, StringComparer.Ordinal));
    }
}

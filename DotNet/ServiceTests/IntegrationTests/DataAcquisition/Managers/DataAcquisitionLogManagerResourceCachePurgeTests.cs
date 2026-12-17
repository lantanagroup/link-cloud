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
/// Soft delete and restore of acquisition logs, against SQL Server, with respect to the resource cache purge.
/// </summary>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class DataAcquisitionLogManagerResourceCachePurgeTests
{
    private readonly DataAcquisitionIntegrationTestFixture _fixture;

    public DataAcquisitionLogManagerResourceCachePurgeTests(DataAcquisitionIntegrationTestFixture fixture)
    {
        _fixture = fixture;
    }

    private static DataAcquisitionLogManager CreateManager(
        IServiceScope scope,
        IResourceCachePurgeQueue? purgeQueue,
        ILogger<DataAcquisitionLogManager>? logger = null)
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

        return new DataAcquisitionLogManager(
            logger ?? new Mock<ILogger<DataAcquisitionLogManager>>().Object,
            scope.ServiceProvider.GetRequiredService<IDatabase>(),
            scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>(),
            scope.ServiceProvider.GetRequiredService<IDataAcquisitionLogQueries>(),
            provider.Object,
            scope.ServiceProvider.GetRequiredService<IAcquisitionStatusPublisher>(),
            resourceCachePurgeQueue: purgeQueue);
    }

    private static async Task<(Guid ReportTrackingId, string FacilityId)> SeedAsync(
        DataAcquisitionDbContext dbContext,
        bool isDeleted,
        params (string CorrelationId, string[] ResourceIds)[] logs)
    {
        var reportTrackingId = Guid.NewGuid();
        var facilityId = $"Facility-{Guid.NewGuid():N}";
        dbContext.ScheduledReports.Add(new ScheduledReportEntity
        {
            ReportTrackingId = reportTrackingId,
            Frequency = ScheduledFrequency.Adhoc,
            StartDate = DateTime.UtcNow.AddDays(-1),
            EndDate = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        foreach (var (correlationId, resourceIds) in logs)
        {
            dbContext.DataAcquisitionLogs.Add(new DataAcquisitionLog
            {
                FacilityId = facilityId,
                CorrelationId = correlationId,
                ReportTrackingId = reportTrackingId,
                IsDeleted = isDeleted,
                ResourceIds = resourceIds.Select(id => new DataAcquisitionLogResourceId { ResourceId = id }).ToList()
            });
        }

        await dbContext.SaveChangesAsync();
        return (reportTrackingId, facilityId);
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

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_QueuesAPurgeForTheReport()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]), ("c2", ["Patient/p1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(true);

        var updated = await CreateManager(scope, queue.Object).SoftDeleteByReportTrackingIdAsync(reportTrackingId.ToString());

        Assert.Equal(2, updated);
        queue.Verify(
            q => q.TryEnqueue(ResourceCachePurgeRequest.ForReport(reportTrackingId)),
            Times.Once);
    }

    [Fact]
    public async Task SoftDeleteByFacilityAsync_QueuesAPurgeForTheFacility()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (_, facilityId) = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(true);

        var updated = await CreateManager(scope, queue.Object).SoftDeleteByFacilityAsync(facilityId);

        Assert.Equal(1, updated);
        queue.Verify(q => q.TryEnqueue(ResourceCachePurgeRequest.ForFacility(facilityId)), Times.Once);
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_QueueIsFull_StillSoftDeletesAndWarns()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Returns(false);
        var logger = new Mock<ILogger<DataAcquisitionLogManager>>();

        var updated = await CreateManager(scope, queue.Object, logger.Object).SoftDeleteByReportTrackingIdAsync(reportTrackingId.ToString());

        Assert.Equal(1, updated);
        VerifyLogged(logger, LogLevel.Warning);
        Assert.True(await dbContext.DataAcquisitionLogs.AsNoTracking()
            .Where(l => l.ReportTrackingId == reportTrackingId).AllAsync(l => l.IsDeleted));
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_QueueThrows_StillSoftDeletesAndLogsTheError()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        queue.Setup(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>())).Throws(new InvalidOperationException("queue broken"));
        var logger = new Mock<ILogger<DataAcquisitionLogManager>>();

        var updated = await CreateManager(scope, queue.Object, logger.Object).SoftDeleteByReportTrackingIdAsync(reportTrackingId.ToString());

        Assert.Equal(1, updated);
        VerifyLogged(logger, LogLevel.Error);
    }

    [Fact]
    public async Task SoftDeleteByReportTrackingIdAsync_WithoutAPurgeQueue_StillSoftDeletes()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, false, ("c1", ["Encounter/e1"]));

        var updated = await CreateManager(scope, null).SoftDeleteByReportTrackingIdAsync(reportTrackingId.ToString());

        Assert.Equal(1, updated);
    }

    [Fact]
    public async Task RestoreByReportTrackingIdAsync_DoesNotQueueAPurgeOrTouchTheCache()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, true, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();
        _fixture.ResourceCacheMock.Invocations.Clear();

        var restored = await CreateManager(scope, queue.Object).RestoreByReportTrackingIdAsync(reportTrackingId.ToString());

        Assert.Equal(1, restored);
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
        Assert.Empty(_fixture.ResourceCacheMock.Invocations);
    }

    [Fact]
    public async Task RestoreByFacilityAsync_DoesNotQueueAPurge()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (_, facilityId) = await SeedAsync(dbContext, true, ("c1", ["Encounter/e1"]));
        var queue = new Mock<IResourceCachePurgeQueue>();

        var restored = await CreateManager(scope, queue.Object).RestoreByFacilityAsync(facilityId);

        Assert.Equal(1, restored);
        queue.Verify(q => q.TryEnqueue(It.IsAny<ResourceCachePurgeRequest>()), Times.Never);
    }

    [Fact]
    public async Task SoftDeleteThenPurge_DeletesEveryCorrelationAndResourceTypeKeyForTheReport()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var (reportTrackingId, _) = await SeedAsync(dbContext, false,
            ("c1", ["Encounter/e1", "Observation/o1"]),
            ("c1", ["Observation/o2", "Patient/p1"]),
            ("c2", ["Condition/x"]));
        var queue = new ResourceCachePurgeQueue();
        var cache = new Mock<IResourceCache>();
        var deleted = new List<string>();
        cache.Setup(c => c.DeleteAsync(It.IsAny<List<string>>(), It.IsAny<CancellationToken>()))
            .Returns<List<string>, CancellationToken>((keys, _) =>
            {
                lock (deleted)
                {
                    deleted.AddRange(keys);
                }

                return Task.CompletedTask;
            });

        await CreateManager(scope, queue).SoftDeleteByReportTrackingIdAsync(reportTrackingId.ToString());

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        ResourceCachePurgeRequest? request = null;
        await foreach (var queued in queue.ReadAllAsync(cts.Token))
        {
            request = queued;
            break;
        }

        Assert.Equal(ResourceCachePurgeRequest.ForReport(reportTrackingId), request);

        var purgeService = new ResourceCachePurgeService(
            dbContext, cache.Object, new Mock<ILogger<ResourceCachePurgeService>>().Object);
        var result = await purgeService.PurgeAsync(request!);

        Assert.Equal(
            new[] { "c1", "c1:Encounter", "c1:Observation", "c1:Patient", "c2", "c2:Condition" },
            deleted.OrderBy(k => k));
        Assert.Equal(new ResourceCachePurgeResult(2, 2, 0, 6, 0), result);
    }
}

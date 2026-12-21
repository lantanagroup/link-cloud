using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.DataAcquisition.Services;

[Trait("Category", "UnitTests")]
public class ResourceCachePurgeQueueTests
{
    [Fact]
    public async Task TryEnqueue_RequestsAreReadBackInOrder()
    {
        var queue = new ResourceCachePurgeQueue();
        var first = ResourceCachePurgeRequest.ForReport(Guid.NewGuid());
        var second = ResourceCachePurgeRequest.ForFacility("F1");

        Assert.True(queue.TryEnqueue(first));
        Assert.True(queue.TryEnqueue(second));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var read = new List<ResourceCachePurgeRequest>();
        await foreach (var request in queue.ReadAllAsync(cts.Token))
        {
            read.Add(request);
            if (read.Count == 2)
            {
                break;
            }
        }

        Assert.Equal([first, second], read);
    }

    [Fact]
    public void TryEnqueue_WhenFull_ReturnsFalse()
    {
        var queue = new ResourceCachePurgeQueue();
        for (var i = 0; i < ResourceCachePurgeQueue.Capacity; i++)
        {
            Assert.True(queue.TryEnqueue(ResourceCachePurgeRequest.ForFacility($"F{i}")));
        }

        Assert.False(queue.TryEnqueue(ResourceCachePurgeRequest.ForFacility("overflow")));
    }
}

[Trait("Category", "UnitTests")]
public class ResourceCachePurgeWorkerTests
{
    [Fact]
    public async Task Worker_RunsEachQueuedPurge_AndKeepsGoingAfterOneFails()
    {
        var queue = new ResourceCachePurgeQueue();
        var logger = new Mock<ILogger<ResourceCachePurgeWorker>>();
        var failing = ResourceCachePurgeRequest.ForFacility("fails");
        var succeeding = ResourceCachePurgeRequest.ForReport(Guid.NewGuid());
        var secondDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seen = new List<ResourceCachePurgeRequest>();

        var purgeService = new Mock<IResourceCachePurgeService>();
        purgeService
            .Setup(s => s.PurgeAsync(It.IsAny<ResourceCachePurgeRequest>(), It.IsAny<CancellationToken>()))
            .Returns<ResourceCachePurgeRequest, CancellationToken>((request, _) =>
            {
                lock (seen)
                {
                    seen.Add(request);
                }

                if (request == failing)
                {
                    throw new InvalidOperationException("database unavailable");
                }

                secondDone.TrySetResult();
                return Task.FromResult(new ResourceCachePurgeResult(1, 1, 0, 2, 0));
            });

        var services = new ServiceCollection();
        services.AddScoped(_ => purgeService.Object);
        using var provider = services.BuildServiceProvider();

        var worker = new ResourceCachePurgeWorker(queue, provider.GetRequiredService<IServiceScopeFactory>(), logger.Object);

        await worker.StartAsync(CancellationToken.None);
        queue.TryEnqueue(failing);
        queue.TryEnqueue(succeeding);

        await secondDone.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await worker.StopAsync(CancellationToken.None);

        Assert.Equal([failing, succeeding], seen);
        logger.Verify(
            l => l.Log(
                LogLevel.Error,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.Is<Exception>(e => e is InvalidOperationException),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }
}

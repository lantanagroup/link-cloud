using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Quartz;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class RetryJobTests
{
    [Theory]
    [InlineData(KafkaTopic.ReportStatusUpdated, Partitioner.Murmur2Random)]
    [InlineData(KafkaTopic.SubmitPayload, null)]
    public async Task Execute_ConfiguresPartitionerForRetryTopic(KafkaTopic topic, Partitioner? expectedPartitioner)
    {
        var retryModel = new RetryModel
        {
            FacilityId = "facility",
            Topic = topic.ToString(),
            Key = "key",
            Value = "value",
            Headers = new Dictionary<string, string>()
        };
        var jobDataMap = new JobDataMap();
        jobDataMap.PutObject("RetryModel", retryModel);

        var context = new Mock<IJobExecutionContext>();
        context.SetupGet(c => c.Trigger.JobDataMap).Returns(jobDataMap);

        var scheduler = new Mock<IScheduler>();
        var schedulerFactory = new Mock<ISchedulerFactory>();
        schedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>())).ReturnsAsync(scheduler.Object);

        ProducerConfig? capturedConfig = null;
        var producerFactory = new Mock<IKafkaProducerFactory<string, string>>();
        producerFactory.Setup(f => f.CreateProducer(It.IsAny<ProducerConfig>(), null, null, false))
            .Callback<ProducerConfig, ISerializer<string>?, ISerializer<string>?, bool>(
                (config, _, _, _) => capturedConfig = config)
            .Returns(Mock.Of<IProducer<string, string>>());

        var job = new RetryJob(NullLogger<RetryJob>.Instance, producerFactory.Object, schedulerFactory.Object,
            Mock.Of<IServiceScopeFactory>());

        await job.Execute(context.Object);

        Assert.NotNull(capturedConfig);
        Assert.Equal(expectedPartitioner, capturedConfig.Partitioner);
    }
}

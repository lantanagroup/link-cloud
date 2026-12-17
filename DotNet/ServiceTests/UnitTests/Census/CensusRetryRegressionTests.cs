using System.Net.Sockets;
using Census.Domain.Entities;
using Confluent.Kafka;
using LantanaGroup.Link.Census.Application.Interfaces;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Messages;
using LantanaGroup.Link.Census.Application.Services;
using LantanaGroup.Link.Census.Domain.Managers;
using LantanaGroup.Link.Census.Listeners;
using LantanaGroup.Link.Shared.Application.Error.Exceptions;
using LantanaGroup.Link.Shared.Application.Error.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Quartz;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using LantanaGroup.Link.Census.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Services;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Census;

public class CensusRetryRegressionTests
{
    [Fact]
    public async Task ExhaustedSqlRetriesAreTransientAtTheAdtListenerBoundary()
    {
        var exhausted = new RetryLimitExceededException("SQL retries exhausted", new SocketException((int)SocketError.ConnectionReset));
        var service = new Mock<IAdtEventService>();
        service.Setup(s => s.ProcessEvents("facility", It.IsAny<ADTAcquired>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(exhausted);
        using var provider = new ServiceCollection().AddSingleton(service.Object).BuildServiceProvider();
        using var listener = new ADTAcquiredListener(Mock.Of<IKafkaConsumerFactory<string, ADTAcquired>>(),
            NullLogger<ADTAcquiredListener>.Instance,
            Mock.Of<IDeadLetterExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>(),
            Mock.Of<ITransientExceptionHandler<ADTAcquiredListener, string, ADTAcquired>>(),
            provider.GetRequiredService<IServiceScopeFactory>(), Mock.Of<IEventProducerService<PatientEvent>>());
        var message = new ConsumeResult<string, ADTAcquired>
        {
            Message = new Message<string, ADTAcquired> { Key = "facility", Value = new ADTAcquired() }
        };

        var exception = await Assert.ThrowsAsync<TransientException>(() => listener.ProcessMessageAsync(message, CancellationToken.None));

        Assert.Same(exhausted, exception.InnerException);
    }

    [Fact]
    public async Task QuartzTimeoutDoesNotReplayTheSqlAndSchedulingUnit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder()
            .UseSqlite(connection, sql => sql.ExecutionStrategy(dependencies =>
                new SqlServerRetryingExecutionStrategy(dependencies)))
            .Options;
        await using var context = new DbContext(options);
        var queries = new Mock<IPatientEventQueries>();
        queries.Setup(q => q.ExecuteSerializableAsync(
                It.IsAny<Func<CancellationToken, Task<CensusConfigSaveResult>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<CensusConfigSaveResult>> operation, CancellationToken token) =>
                context.ExecuteInTransactionAsync(operation, token));
        var configs = new Mock<IBaseEntityRepository<CensusConfigEntity>>();
        configs.Setup(r => r.AddAsync(It.IsAny<CensusConfigEntity>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CensusConfigEntity entity, CancellationToken _) => entity);
        var tenant = new Mock<ITenantApiService>();
        tenant.Setup(t => t.CheckFacilityExists("facility", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var scheduler = Mock.Of<IScheduler>();
        var factory = new Mock<ISchedulerFactory>();
        factory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>())).ReturnsAsync(scheduler);
        var scheduling = new Mock<ICensusSchedulingRepository>();
        var failure = new TimeoutException("Quartz timed out.");
        scheduling.Setup(r => r.UpdateJobsForFacility(It.IsAny<CensusConfigEntity>(), scheduler))
            .Callback(() => Assert.NotNull(context.Database.CurrentTransaction))
            .ThrowsAsync(failure);

        var manager = new CensusConfigManager(NullLogger<CensusConfigManager>.Instance, configs.Object,
            tenant.Object, factory.Object, scheduling.Object, queries.Object);
        var actual = await Assert.ThrowsAsync<TimeoutException>(() => manager.AddOrUpdateCensusConfig(
            new CensusConfigModel { FacilityId = "facility", ScheduledTrigger = "0 0 6 * * ?" }));

        Assert.Same(failure, actual);
        configs.Verify(r => r.AddAsync(It.IsAny<CensusConfigEntity>(), It.IsAny<CancellationToken>()), Times.Once);
        scheduling.Verify(r => r.UpdateJobsForFacility(It.IsAny<CensusConfigEntity>(), scheduler), Times.Once);
        Assert.Null(context.Database.CurrentTransaction);
    }
}

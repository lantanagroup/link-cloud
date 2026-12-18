using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Domain.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Quartz;
using QueryDispatch.Application.Settings;
using QueryDispatch.Domain;
using QueryDispatch.Domain.Context;
using QueryDispatch.Domain.Managers;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.QueryDispatch;

/// <summary>
/// What the configuration delete reports back, which is what its audit event names: the id of the row
/// this call removed, and nothing when it removed none.
/// </summary>
[Trait("Category", "UnitTests")]
public sealed class QueryDispatchConfigurationDeleteTests
{
    private const string FacilityId = "delete-facility";

    private readonly DbContextOptions<QueryDispatchDbContext> _options =
        new DbContextOptionsBuilder<QueryDispatchDbContext>()
            .UseInMemoryDatabase($"QueryDispatchDelete_{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

    private readonly Mock<IScheduler> _scheduler = new();
    private readonly JobKey _jobKey = new(FacilityId, nameof(KafkaTopic.PatientEvent));

    [Fact]
    public async Task ReturnsTheIdOfTheConfigurationItDeleted()
    {
        var config = await AStoredConfigAsync();

        var deletedId = await DeleteAsync();

        Assert.Equal(config.Id, deletedId);
        Assert.Equal(0, await StoredCountAsync());
    }

    [Fact]
    public async Task ReturnsNothingAndLeavesQuartzAlone_WhenTheFacilityHasNoConfiguration()
    {
        var deletedId = await DeleteAsync();

        Assert.Null(deletedId);
        _scheduler.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Removing the job can fail and Quartz cannot be rolled back, so it happens while the row is still
    /// there. Done the other way round, a failure would leave a deleted row that no audit event records.
    /// </summary>
    [Fact]
    public async Task RemovesTheJobWhileTheConfigurationIsStillStored()
    {
        await AStoredConfigAsync();
        var storedWhenTheJobWasRemoved = -1;
        _scheduler.Setup(scheduler => scheduler.CheckExists(_jobKey, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _scheduler.Setup(scheduler => scheduler.DeleteJob(_jobKey, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                storedWhenTheJobWasRemoved = await StoredCountAsync();
                return true;
            });

        await DeleteAsync();

        Assert.Equal(1, storedWhenTheJobWasRemoved);
        Assert.Equal(0, await StoredCountAsync());
    }

    [Fact]
    public async Task LeavesTheConfigurationInPlace_WhenRemovingTheJobFails()
    {
        await AStoredConfigAsync();
        _scheduler.Setup(scheduler => scheduler.CheckExists(_jobKey, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new SchedulerException("quartz store unavailable"));

        await Assert.ThrowsAsync<ApplicationException>(() => DeleteAsync());

        Assert.Equal(1, await StoredCountAsync());
    }

    /// <summary>
    /// Two deletes can both read the row before either removes it. The one that loses removed nothing,
    /// so it must not report the id as its own.
    /// </summary>
    [Fact]
    public async Task ReturnsNothing_WhenAnotherRequestRemovedTheConfigurationFirst()
    {
        await AStoredConfigAsync();
        _scheduler.Setup(scheduler => scheduler.CheckExists(_jobKey, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                //the other request wins between this call's read and its delete
                await using var other = new QueryDispatchDbContext(_options);
                other.QueryDispatchConfigurations.RemoveRange(other.QueryDispatchConfigurations);
                await other.SaveChangesAsync();
                return false;
            });

        var deletedId = await DeleteAsync();

        Assert.Null(deletedId);
        Assert.Equal(0, await StoredCountAsync());
    }

    [Fact]
    public async Task ForwardsTheCallersTokenToQuartz()
    {
        await AStoredConfigAsync();
        using var source = new CancellationTokenSource();
        _scheduler.Setup(scheduler => scheduler.CheckExists(_jobKey, source.Token)).ReturnsAsync(true);

        await DeleteAsync(source.Token);

        _scheduler.Verify(scheduler => scheduler.CheckExists(_jobKey, source.Token), Times.Once);
        _scheduler.Verify(scheduler => scheduler.DeleteJob(_jobKey, source.Token), Times.Once);
    }

    private async Task<string?> DeleteAsync(CancellationToken cancellationToken = default)
    {
        await using var context = new QueryDispatchDbContext(_options);

        var database = new Mock<IDatabase>();
        database.SetupGet(db => db.QueryDispatchConfigurationRepo).Returns(
            new DataEntityRepository<QueryDispatchConfigurationEntity>(
                NullLogger<BaseEntityRepository<QueryDispatchConfigurationEntity, QueryDispatchDbContext>>.Instance, context));

        var schedulerFactory = new Mock<ISchedulerFactory>();
        schedulerFactory.Setup(factory => factory.GetScheduler(It.IsAny<CancellationToken>())).ReturnsAsync(_scheduler.Object);

        var manager = new QueryDispatchConfigurationManager(
            NullLogger<QueryDispatchConfigurationManager>.Instance, database.Object, schedulerFactory.Object, context);

        return await manager.DeleteConfigEntity(FacilityId, cancellationToken);
    }

    private async Task<QueryDispatchConfigurationEntity> AStoredConfigAsync()
    {
        await using var context = new QueryDispatchDbContext(_options);

        var config = new QueryDispatchConfigurationEntity
        {
            Id = Guid.NewGuid().ToString(),
            FacilityId = FacilityId,
            CreateDate = DateTime.UtcNow,
            DispatchSchedules = [new DispatchSchedule { Event = QueryDispatchConstants.EventType.Discharge, Duration = "PT1H" }]
        };
        context.QueryDispatchConfigurations.Add(config);
        await context.SaveChangesAsync();

        return config;
    }

    private async Task<int> StoredCountAsync()
    {
        await using var context = new QueryDispatchDbContext(_options);

        return await context.QueryDispatchConfigurations.CountAsync(config => config.FacilityId == FacilityId);
    }
}

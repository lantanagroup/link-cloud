using ServiceTests.TestHelpers;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportScheduleCommitRetryTests(ReportSqlServerIntegrationTestFixture fixture)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateWithGeneratedId_TransientCommitFailure_ReturnsTheOneCommittedSchedule(bool beforeCommit, bool requestStatusRefresh)
    {
        var interceptor = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));
        var model = new ReportScheduleModel
        {
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };

        var result = requestStatusRefresh
            ? await manager.AddWithStatusRefreshAsync(model, CancellationToken.None)
            : await manager.AddAsync(model, CancellationToken.None);

        Assert.Equal(beforeCommit ? 2 : 1, interceptor.AttemptCount);
        Assert.NotEqual(Guid.Empty, result.Id);

        await using var readContext = new ReportDbContext(options);
        var schedule = await readContext.ReportSchedule.Include(item => item.ReportTypes)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(result.Id, schedule.Id);
        Assert.Equal(requestStatusRefresh ? 1 : 0, await readContext.ReportScheduleStatusRefreshRequest
            .CountAsync(request => request.ReportScheduleId == schedule.Id));
        Assert.Equal("test-report-type", Assert.Single(schedule.ReportTypes).ReportType);
        var population = await readContext.ReportPopulation.Include(item => item.GroupPopulations)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(schedule.Id, population.ReportScheduleId);
        Assert.Equal("initial-population", Assert.Single(population.GroupPopulations).PopulationId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateWithSuppliedId_TransientCommitFailure_SurfacesErrorWithoutReplay(bool beforeCommit, bool requestStatusRefresh)
    {
        var interceptor = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor).Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };

        await Assert.ThrowsAsync<TimeoutException>(() => requestStatusRefresh
            ? manager.AddWithStatusRefreshAsync(model, CancellationToken.None)
            : manager.AddAsync(model, CancellationToken.None));

        Assert.Equal(1, interceptor.AttemptCount);
        await using var readContext = new ReportDbContext(options);
        Assert.Equal(!beforeCommit, await readContext.ReportSchedule.AnyAsync(schedule => schedule.Id == model.Id));
        Assert.Equal(beforeCommit ? 0 : 1, await readContext.ReportPopulation.CountAsync(population => population.ReportScheduleId == model.Id));
        Assert.Equal(!beforeCommit && requestStatusRefresh ? 1 : 0, await readContext.ReportScheduleStatusRefreshRequest
            .CountAsync(request => request.ReportScheduleId == model.Id));
    }

    [Fact]
    public async Task AddWithStatusRefreshAsync_RolledBackCreateCannotClaimAnotherWritersSchedule()
    {
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };
        var otherOptions = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry()).Options;
        var interceptor = new FailFirstCommit(beforeCommit: true, async token =>
        {
            await using var otherContext = new ReportDbContext(otherOptions);
            var otherManager = new ReportScheduledManager(otherContext, NullLogger<ReportScheduledManager>.Instance,
                Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(otherContext, NullLogger<ReportPopulationManager>.Instance));
            await otherManager.AddAsync(model, token);
        });
        var options = new DbContextOptionsBuilder<ReportDbContext>(otherOptions).AddInterceptors(interceptor).Options;
        await using var context = new ReportDbContext(options);
        var manager = new ReportScheduledManager(context, NullLogger<ReportScheduledManager>.Instance,
            Mock.Of<IQuartzJobHelper>(), new ReportPopulationManager(context, NullLogger<ReportPopulationManager>.Instance));

        await Assert.ThrowsAsync<TimeoutException>(() => manager.AddWithStatusRefreshAsync(model, CancellationToken.None));

        Assert.Equal(1, interceptor.AttemptCount);
        await using var readContext = new ReportDbContext(otherOptions);
        Assert.Equal(1, await readContext.ReportSchedule.CountAsync(schedule => schedule.Id == model.Id));
        Assert.False(await readContext.ReportScheduleStatusRefreshRequest.AnyAsync(request => request.ReportScheduleId == model.Id));
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_LostCommitAcknowledgementWithoutVerification_DoesNotReplay()
    {
        var interceptor = new FailFirstCommit(beforeCommit: false);
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(fixture.ConnectionString, sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new ReportDbContext(options);
        var facilityId = Guid.NewGuid().ToString();

        await Assert.ThrowsAsync<TimeoutException>(() => context.ExecuteInTransactionAsync(async token =>
        {
            context.ReportSchedule.Add(new ReportSchedule
            {
                Id = Guid.NewGuid(),
                FacilityId = facilityId,
                CreateDate = DateTime.UtcNow,
                ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
                ReportEndDate = DateTimeOffset.UtcNow
            });
            await context.SaveChangesAsync(token);
        }));

        Assert.Equal(1, interceptor.AttemptCount);
        Assert.Equal(1, await context.ReportSchedule.CountAsync(item => item.FacilityId == facilityId));
    }
}

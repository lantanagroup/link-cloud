using System.Data.Common;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AddAsync_TransientCommitFailure_ReturnsTheOneCommittedSchedule(bool suppliedId, bool beforeCommit)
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
            Id = suppliedId ? Guid.NewGuid() : Guid.Empty,
            FacilityId = Guid.NewGuid().ToString(),
            ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
            ReportEndDate = DateTimeOffset.UtcNow,
            ReportTypes = ["test-report-type"]
        };

        var result = await manager.AddAsync(model, CancellationToken.None);

        Assert.Equal(beforeCommit ? 2 : 1, interceptor.AttemptCount);
        Assert.NotEqual(Guid.Empty, result.Id);
        if (suppliedId)
            Assert.Equal(model.Id, result.Id);

        await using var readContext = new ReportDbContext(options);
        var schedule = await readContext.ReportSchedule.Include(item => item.ReportTypes)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(result.Id, schedule.Id);
        Assert.Equal("test-report-type", Assert.Single(schedule.ReportTypes).ReportType);
        var population = await readContext.ReportPopulation.Include(item => item.GroupPopulations)
            .SingleAsync(item => item.FacilityId == model.FacilityId);
        Assert.Equal(schedule.Id, population.ReportScheduleId);
        Assert.Equal("initial-population", Assert.Single(population.GroupPopulations).PopulationId);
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

    private sealed class FailFirstCommit(bool beforeCommit) : DbTransactionInterceptor
    {
        public int AttemptCount { get; private set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (++AttemptCount == 1 && beforeCommit)
                throw new TimeoutException("The transaction did not commit.");

            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (AttemptCount == 1 && !beforeCommit)
                throw new TimeoutException("The database committed before the client got an acknowledgement.");

            return Task.CompletedTask;
        }
    }
}

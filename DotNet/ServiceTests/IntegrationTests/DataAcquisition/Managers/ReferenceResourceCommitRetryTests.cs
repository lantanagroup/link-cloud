using DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Api.Configuration;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Services;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Context;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Entities;
using LantanaGroup.Link.DataAcquisition.Domain.Infrastructure.Models.QueryConfig;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ServiceTests.TestHelpers;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.DataAcquisition.Managers;

[Collection("IntegrationTests")]
public class ReferenceResourceCommitRetryTests(DataAcquisitionIntegrationTestFixture fixture)
{
    [Fact]
    public async Task CreateBatchAsync_RolledBackInsert_CannotVerifyWithCaseVariant()
    {
        using var scope = fixture.ServiceProvider.CreateScope();
        var setup = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseSqlServer(setup.Database.GetConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        var facility = Guid.NewGuid().ToString();
        var failure = new FailFirstCommit(beforeCommit: true, async token =>
        {
            await using var other = new DataAcquisitionDbContext(options);
            await new ReferenceResourcesManager(other).CreateBatchAsync([CreateModel("abc")], token);
        });
        await using var writer = new DataAcquisitionDbContext(new DbContextOptionsBuilder<DataAcquisitionDbContext>(options)
            .AddInterceptors(failure).Options);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() =>
            new ReferenceResourcesManager(writer).CreateBatchAsync([CreateModel("ABC")]));
        Assert.Equal(2601, Assert.IsType<SqlException>(exception.InnerException).Number);
        Assert.Equal("abc", await setup.ReferenceResources.Where(row => row.FacilityId == facility)
            .Select(row => row.ResourceId).SingleAsync());

        CreateReferenceResourcesModel CreateModel(string id) => new()
        {
            FacilityId = facility, ResourceType = "Location", ResourceId = id, ReferenceResource = "{}"
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchAndPersistAsync_TransientCommitError_PreservesInsertedCount(bool beforeCommit)
    {
        using var scope = fixture.ServiceProvider.CreateScope();
        var setup = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = new DataAcquisitionLog
        {
            FacilityId = Guid.NewGuid().ToString(),
            CorrelationId = Guid.NewGuid().ToString(),
            ReferenceResourceType = "Location",
            QueryPhase = QueryPhase.Initial,
            ReportableEvent = ReportableEvent.EOD
        };
        setup.DataAcquisitionLogs.Add(log);
        await setup.SaveChangesAsync();

        var failure = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseSqlServer(setup.Database.GetConnectionString(), sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(failure)
            .Options;
        await using var context = new DataAcquisitionDbContext(options);
        var plans = new Mock<IQueryPlanQueries>();
        plans.Setup(query => query.GetAsync(log.FacilityId, Frequency.Daily, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QueryPlanModel
            {
                InitialQueries = new() { ["Location"] = new ReferenceQueryConfig { ResourceType = "Location" } }
            });
        var service = new ReferenceResourceService(NullLogger<ReferenceResourceService>.Instance,
            Mock.Of<IReferenceResourcesQueries>(), Mock.Of<IReferenceResourcesManager>(), Mock.Of<IDataAcquisitionLogManager>(),
            plans.Object, context, Mock.Of<IResourceCache>(), Mock.Of<ILocationMappingService>());
        var accumulator = new DiscoveredReferenceAccumulator();
        accumulator.Add("Location", "one");
        accumulator.Add("Location", "two");

        var count = await service.FetchAndPersistAsync(new()
        {
            FacilityId = log.FacilityId,
            CorrelationId = log.CorrelationId,
            QueryPhase = log.QueryPhase,
            ReportableEvent = log.ReportableEvent
        }, accumulator);

        Assert.Equal(2, count);
        Assert.Equal(beforeCommit ? 2 : 1, failure.AttemptCount);
        Assert.Equal(2, await context.PendingReferenceIds.CountAsync(row => row.DataAcquisitionLogId == log.Id));
    }

    [Fact]
    public async Task FetchAndPersistAsync_FailedInsert_LeavesTheContextUsable()
    {
        using var scope = fixture.ServiceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var log = new DataAcquisitionLog
        {
            FacilityId = Guid.NewGuid().ToString(),
            CorrelationId = Guid.NewGuid().ToString(),
            ReferenceResourceType = "Location",
            QueryPhase = QueryPhase.Initial,
            ReportableEvent = ReportableEvent.EOD
        };
        context.DataAcquisitionLogs.Add(log);
        await context.SaveChangesAsync();
        var plans = new Mock<IQueryPlanQueries>();
        plans.Setup(query => query.GetAsync(log.FacilityId, Frequency.Daily, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QueryPlanModel
            {
                InitialQueries = new() { ["Location"] = new ReferenceQueryConfig { ResourceType = "Location" } }
            });
        var service = new ReferenceResourceService(NullLogger<ReferenceResourceService>.Instance,
            Mock.Of<IReferenceResourcesQueries>(), Mock.Of<IReferenceResourcesManager>(), Mock.Of<IDataAcquisitionLogManager>(),
            plans.Object, context, Mock.Of<IResourceCache>(), Mock.Of<ILocationMappingService>());
        var accumulator = new DiscoveredReferenceAccumulator();
        // Longer than the column, so SQL Server rejects the insert.
        accumulator.Add("Location", new string('x', 5000));

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => service.FetchAndPersistAsync(new()
        {
            FacilityId = log.FacilityId,
            CorrelationId = log.CorrelationId,
            QueryPhase = log.QueryPhase,
            ReportableEvent = log.ReportableEvent
        }, accumulator));

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, await context.SaveChangesAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateBatchAsync_TransientCommitError_StoresEveryGroupOnce(bool beforeCommit)
    {
        using var scope = fixture.ServiceProvider.CreateScope();
        var setup = scope.ServiceProvider.GetRequiredService<DataAcquisitionDbContext>();
        var failure = new FailFirstCommit(beforeCommit);
        var options = new DbContextOptionsBuilder<DataAcquisitionDbContext>()
            .UseSqlServer(setup.Database.GetConnectionString(), sql => sql.EnableLinkSqlServerRetry())
            .AddInterceptors(failure)
            .Options;
        await using var context = new DataAcquisitionDbContext(options);
        var manager = new ReferenceResourcesManager(context);
        var facility = Guid.NewGuid().ToString();

        await manager.CreateBatchAsync([
            new CreateReferenceResourcesModel { FacilityId = facility, ResourceType = "Location", ResourceId = "one", ReferenceResource = "{}" },
            new CreateReferenceResourcesModel { FacilityId = facility, ResourceType = "Organization", ResourceId = "two", ReferenceResource = "{}" }
        ]);

        Assert.Equal(beforeCommit ? 3 : 2, failure.AttemptCount);
        Assert.Equal(new[] { "one", "two" }, await context.ReferenceResources.Where(row => row.FacilityId == facility)
            .OrderBy(row => row.ResourceId).Select(row => row.ResourceId).ToArrayAsync());
    }
}

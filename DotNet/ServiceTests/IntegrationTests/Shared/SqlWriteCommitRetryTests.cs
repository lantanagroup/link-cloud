using Confluent.Kafka;
using IntegrationTests.Normalization;
using LantanaGroup.Link.Account.Application.Models;
using LantanaGroup.Link.Account.Domain.Entities;
using LantanaGroup.Link.Account.Persistence;
using LantanaGroup.Link.Account.Persistence.Repositories;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Domain.Repositories.Implementations;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Data.Repository;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Models;
using LantanaGroup.Link.Tenant.Repository.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Quartz;
using QueryDispatch.Domain;
using QueryDispatch.Domain.Context;
using QueryDispatch.Domain.Managers;
using ServiceTests.TestHelpers;
using Claim = System.Security.Claims.Claim;
using IDatabase = QueryDispatch.Domain.IDatabase;
using Task = System.Threading.Tasks.Task;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;

namespace IntegrationTests.Shared;

[Collection(SqlServerCollection.Name)]
[Trait("Category", "IntegrationTests")]
public class SqlWriteCommitRetryTests(NormalizationSqlServerFixture sqlServer)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AddClaim_LostCommitAcknowledgement_DoesNotDuplicateClaim(bool batch)
    {
        var connectionString = NewDatabaseConnectionString();
        var options = new DbContextOptionsBuilder<AccountDbContext>()
            .UseSqlServer(connectionString, sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new AccountDbContext(options);
        await setup.Database.EnsureCreatedAsync();
        var user = new LinkUser { Id = Guid.NewGuid(), Email = "claim-test@example.org", CreatedOn = DateTime.UtcNow };
        setup.Users.Add(user);
        await setup.SaveChangesAsync();

        var failure = new FailFirstCommit(beforeCommit: false);
        await using var writer = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>(options)
            .AddInterceptors(failure).Options);
        var repository = new UserRepository(NullLogger<UserRepository>.Instance, writer, Options.Create(new UserManagementSettings()));
        var claim = new Claim("permission", "test-grant");

        await Assert.ThrowsAsync<TimeoutException>(() => batch
            ? repository.AddClaimsToUserAsync(user.Id, [claim])
            : repository.AddClaimToUserAsync(user.Id, claim));

        Assert.Equal(1, failure.AttemptCount);
        var stored = await setup.Set<LinkUserClaim>().AsNoTracking().SingleAsync(item => item.UserId == user.Id);
        Assert.Equal(claim.Type, stored.ClaimType);
        Assert.Equal(claim.Value, stored.ClaimValue);
        Assert.True(await repository.RemoveClaimFromUserAsync(user.Id, claim));
        Assert.False(await setup.Set<LinkUserClaim>().AnyAsync(item => item.UserId == user.Id));
    }

    [Fact]
    public async Task AddRoleClaim_LostCommitAcknowledgement_LeavesOneRevocableClaim()
    {
        var options = new DbContextOptionsBuilder<AccountDbContext>()
            .UseSqlServer(NewDatabaseConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new AccountDbContext(options);
        await setup.Database.EnsureCreatedAsync();
        var role = new LinkRole { Id = Guid.NewGuid(), Name = "retry-test" };
        setup.Roles.Add(role);
        await setup.SaveChangesAsync();

        var failure = new FailFirstCommit(beforeCommit: false);
        await using var writer = new AccountDbContext(new DbContextOptionsBuilder<AccountDbContext>(options)
            .AddInterceptors(failure).Options);
        var repository = new RoleRepository(writer);
        var claim = new Claim("permission", "test-grant");

        await Assert.ThrowsAsync<TimeoutException>(() => repository.AddClaimAsync(role.Id, claim));
        Assert.Equal(1, failure.AttemptCount);
        Assert.True(await new RoleRepository(setup).AddClaimAsync(role.Id, claim));
        Assert.Equal(1, await setup.Set<LinkRoleClaim>().CountAsync(item => item.RoleId == role.Id));
        Assert.True(await new RoleRepository(setup).RemoveClaimAsync(role.Id, claim));
        Assert.False(await setup.Set<LinkRoleClaim>().AnyAsync(item => item.RoleId == role.Id));
    }

    [Fact]
    public async Task SaveQueryDispatchConfig_LostCommitAcknowledgement_PreservesNewerSchedule()
    {
        var options = new DbContextOptionsBuilder<QueryDispatchDbContext>()
            .UseSqlServer(NewDatabaseConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new QueryDispatchDbContext(options);
        await setup.Database.EnsureCreatedAsync();
        var config = new QueryDispatchConfigurationEntity
        {
            FacilityId = "retry-test", DispatchSchedules = [new DispatchSchedule { Duration = "PT1H" }]
        };
        setup.QueryDispatchConfigurations.Add(config);
        await setup.SaveChangesAsync();

        var failure = new FailFirstCommit(beforeCommit: false, async token =>
        {
            await using var concurrent = new QueryDispatchDbContext(options);
            var current = await concurrent.QueryDispatchConfigurations.SingleAsync(item => item.Id == config.Id, token);
            Assert.Equal("PT2H", Assert.Single(current.DispatchSchedules).Duration);
            current.DispatchSchedules = [new DispatchSchedule { Duration = "PT3H" }];
            await concurrent.SaveChangesAsync(token);
        });
        await using var writer = new QueryDispatchDbContext(new DbContextOptionsBuilder<QueryDispatchDbContext>(options)
            .AddInterceptors(failure).Options);
        var producer = new Mock<IProducer<string, AuditEventMessage>>(MockBehavior.Strict);
        var manager = new QueryDispatchConfigurationManager(NullLogger<QueryDispatchConfigurationManager>.Instance,
            Mock.Of<IDatabase>(), Mock.Of<ISchedulerFactory>(), producer.Object, writer);

        var exception = await Assert.ThrowsAsync<ApplicationException>(() => manager.SaveConfigEntity(config,
            [new DispatchSchedule { Duration = "PT2H" }], CancellationToken.None));

        Assert.IsType<TimeoutException>(exception.InnerException);
        Assert.Equal(1, failure.AttemptCount);
        producer.VerifyNoOtherCalls();
        var saved = await setup.QueryDispatchConfigurations.AsNoTracking().SingleAsync(item => item.Id == config.Id);
        Assert.Equal("PT3H", Assert.Single(saved.DispatchSchedules).Duration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateReportEntry_TransientCommitFailure_PersistsOneMeasureReport(bool beforeCommit)
    {
        var options = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlServer(NewDatabaseConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new ReportDbContext(options);
        await setup.Database.EnsureCreatedAsync();
        var schedule = new ReportSchedule { Id = Guid.NewGuid(), FacilityId = "retry-test" };
        var entry = new ReportEntry { Id = Guid.NewGuid(), FacilityId = schedule.FacilityId, PatientId = "patient", ReportSchedule = schedule };
        setup.ReportEntry.Add(entry);
        await setup.SaveChangesAsync();

        var failure = new FailFirstCommit(beforeCommit);
        await using var writer = new ReportDbContext(new DbContextOptionsBuilder<ReportDbContext>(options)
            .AddInterceptors(failure).Options);
        writer.Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        var manager = new ReportEntryManager(writer, Mock.Of<IReportServiceMetrics>(),
            NullLogger<ReportEntryManager>.Instance, Mock.Of<IReportScheduledManager>());

        await manager.UpdateAsync(new ReportEntryModel
        {
            Id = entry.Id,
            MeasureReports = [new EntryMeasureReportModel { ReportType = "measure", ResourceCount = new Dictionary<string, int>() }]
        }, CancellationToken.None);

        Assert.Equal(1, await setup.Set<EntryMeasureReport>().CountAsync(row => row.ReportEntryId == entry.Id));
        Assert.Equal(beforeCommit ? 2 : 1, failure.AttemptCount);
    }

    [Fact]
    public async Task CreateFacility_LostCommitAcknowledgment_ReturnsThePersistedFacility()
    {
        var options = new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlServer(NewDatabaseConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new TenantDbContext(options);
        await setup.Database.EnsureCreatedAsync();

        var failure = new FailFirstCommit(beforeCommit: false);
        await using var writer = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>(options)
            .AddInterceptors(failure).Options);
        writer.Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        using var httpClient = new HttpClient();
        var manager = new FacilityManager(NullLogger<FacilityManager>.Instance, httpClient, new FacilityRepository(writer),
            Mock.Of<IFacilityQueries>(), Options.Create(new ServiceRegistry()), Options.Create(new MeasureConfig { CheckIfMeasureExists = false }),
            Options.Create(new LinkTokenServiceSettings()), Mock.Of<ICreateSystemToken>(), Options.Create(new LinkBearerServiceOptions()),
            new FacilityIdSettings { NumericOnlyFacilityId = false }, writer);
        var facility = new Facility
        {
            FacilityId = "retry-test", FacilityName = "Retry test", TimeZone = "America/Chicago",
            ScheduledReports = new ScheduledReportModel { Daily = [], Weekly = [], Monthly = [] }
        };

        await manager.CreateAsync(facility);

        Assert.Equal(facility.Id, await setup.Set<Facility>().Select(item => item.Id).SingleAsync());
        Assert.Equal(1, failure.AttemptCount);
    }

    [Fact]
    public async Task CreatePatientDispatch_LostCommitAcknowledgment_SchedulesOneTrigger()
    {
        var options = new DbContextOptionsBuilder<QueryDispatchDbContext>()
            .UseSqlServer(NewDatabaseConnectionString(), sql => sql.EnableLinkSqlServerRetry()).Options;
        await using var setup = new QueryDispatchDbContext(options);
        await setup.Database.EnsureCreatedAsync();

        var failure = new FailFirstCommit(beforeCommit: false);
        await using var writer = new QueryDispatchDbContext(new DbContextOptionsBuilder<QueryDispatchDbContext>(options)
            .AddInterceptors(failure).Options);
        writer.Database.AutoTransactionBehavior = AutoTransactionBehavior.Always;
        var scheduler = new Mock<IScheduler>();
        scheduler.Setup(s => s.GetTriggersOfJob(It.IsAny<JobKey>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ITrigger>());
        var schedulerFactory = new Mock<ISchedulerFactory>();
        schedulerFactory.Setup(f => f.GetScheduler(It.IsAny<CancellationToken>())).ReturnsAsync(scheduler.Object);
        var database = new Mock<IDatabase>();
        database.SetupGet(d => d.PatientDispatchRepo).Returns(new DataEntityRepository<PatientDispatchEntity>(
            NullLogger<BaseEntityRepository<PatientDispatchEntity, QueryDispatchDbContext>>.Instance, writer));
        var manager = new PatientDispatchManager(NullLogger<QueryDispatchConfigurationManager>.Instance, database.Object,
            schedulerFactory.Object, Mock.Of<IProducer<string, AuditEventMessage>>(), writer);
        var dispatch = new PatientDispatchEntity
        {
            FacilityId = "retry-test", PatientId = "patient", CorrelationId = "correlation",
            TriggerDate = DateTime.UtcNow.AddHours(1), ScheduledReportPeriods = []
        };

        Assert.Equal(dispatch.FacilityId, await manager.createPatientDispatch(dispatch));

        Assert.Equal(dispatch.Id, await setup.Set<PatientDispatchEntity>().Select(item => item.Id).SingleAsync());
        scheduler.Verify(s => s.ScheduleJob(It.IsAny<ITrigger>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(1, failure.AttemptCount);
    }

    private string NewDatabaseConnectionString() => new SqlConnectionStringBuilder(sqlServer.ConnectionString)
    {
        InitialCatalog = $"WriteRetry_{Guid.NewGuid():N}"
    }.ConnectionString;
}

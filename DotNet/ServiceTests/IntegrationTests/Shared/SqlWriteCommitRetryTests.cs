using Confluent.Kafka;
using IntegrationTests.Normalization;
using LantanaGroup.Link.Account.Application.Models;
using LantanaGroup.Link.Account.Domain.Entities;
using LantanaGroup.Link.Account.Persistence;
using LantanaGroup.Link.Account.Persistence.Repositories;
using LantanaGroup.Link.QueryDispatch.Domain.Entities;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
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
using Task = System.Threading.Tasks.Task;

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

    private string NewDatabaseConnectionString() => new SqlConnectionStringBuilder(sqlServer.ConnectionString)
    {
        InitialCatalog = $"WriteRetry_{Guid.NewGuid():N}"
    }.ConnectionString;
}

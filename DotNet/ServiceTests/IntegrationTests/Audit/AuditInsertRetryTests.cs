using LantanaGroup.Link.Audit.Domain.Entities;
using LantanaGroup.Link.Audit.Persistance;
using LantanaGroup.Link.Audit.Persistance.Repositories;
using LantanaGroup.Link.Shared.Application.Extensions;
using Link.LocalDev;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceTests.TestHelpers;
using Testcontainers.MsSql;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Audit;

[Collection("IntegrationTests")]
public class AuditInsertRetryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddAsync_TransientCommitError_PersistsExactlyOneAuditRow(bool beforeCommit)
    {
        await using var sql = new MsSqlBuilder(DevStackImages.SqlServer.Reference).Build();
        await sql.StartAsync();
        var builder = new DbContextOptionsBuilder<AuditDbContext>()
            .UseSqlServer(sql.GetConnectionString(), options => options.EnableLinkSqlServerRetry());
        await using (var schema = new AuditDbContext(builder.Options))
            await schema.Database.EnsureCreatedAsync();

        var failure = new FailFirstCommit(beforeCommit);
        await using var context = new AuditDbContext(builder.AddInterceptors(failure).Options);
        var repository = new AuditLogRepository(NullLogger<AuditLogRepository>.Instance, context);
        var auditId = AuditId.NewId();

        Assert.True(await repository.AddAsync(new AuditLog { AuditId = auditId }));
        Assert.Equal(beforeCommit ? 2 : 1, failure.AttemptCount);
        Assert.Equal(1, await context.AuditLogs.AsNoTracking().CountAsync(log => log.AuditId == auditId));
    }
}

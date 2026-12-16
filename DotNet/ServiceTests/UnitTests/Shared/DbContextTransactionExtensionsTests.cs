using LantanaGroup.Link.Shared.Application.Extensions;
using Microsoft.EntityFrameworkCore;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Shared;

[Trait("Category", "UnitTests")]
public class DbContextTransactionExtensionsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveTransactionIsRejectedBeforeRunningTheOperationOrClearingTrackedChanges(bool verifyCommit)
    {
        var options = new DbContextOptionsBuilder()
            .UseSqlite("Data Source=:memory:")
            .Options;
        await using var context = new TestDbContext(options);
        await using var outerTransaction = await context.Database.BeginTransactionAsync();
        var pendingEntry = context.Add(new TestRecord { Id = 1 });
        var operationRan = false;
        Func<CancellationToken, Task<bool>>? verifySucceeded = verifyCommit
            ? _ => Task.FromResult(true)
            : null;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.ExecuteInTransactionAsync(_ =>
            {
                operationRan = true;
                return Task.FromResult(true);
            }, verifySucceeded: verifySucceeded));

        Assert.Contains("ExecuteInTransactionAsync requires a DbContext without an active transaction", exception.Message);
        Assert.False(operationRan);
        Assert.Same(outerTransaction, context.Database.CurrentTransaction);
        Assert.Equal(EntityState.Added, pendingEntry.State);
    }

    private sealed class TestDbContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<TestRecord>();
        }
    }

    private sealed class TestRecord
    {
        public int Id { get; set; }
    }
}

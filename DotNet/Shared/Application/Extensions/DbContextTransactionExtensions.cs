using Microsoft.EntityFrameworkCore;

namespace LantanaGroup.Link.Shared.Application.Extensions;

public static class DbContextTransactionExtensions
{
    /// <summary>
    /// Runs a database operation and commits it inside the context's configured execution strategy.
    /// Disposing an uncommitted transaction rolls it back.
    /// </summary>
    /// <remarks>
    /// Call with a dedicated unit of work. The change tracker is cleared before every attempt,
    /// including the first. The operation must load its own state, save its changes, and tolerate
    /// replay, including when the database committed but the client could not confirm the commit.
    /// </remarks>
    public static Task ExecuteInTransactionAsync(
        this DbContext context,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        var strategy = context.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async token =>
        {
            context.ChangeTracker.Clear();

            await using var transaction = await context.Database.BeginTransactionAsync(token);
            await operation(token);
            await transaction.CommitAsync(token);
        }, cancellationToken);
    }
}

using System.Runtime.ExceptionServices;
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
    /// replay before commit. A commit error surfaces to the caller when no verification is supplied.
    /// </remarks>
    public static Task ExecuteInTransactionAsync(
        this DbContext context,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
        => context.ExecuteInTransactionAsync(async token =>
        {
            await operation(token);
            return true;
        }, cancellationToken);

    /// <summary>Runs a database operation and returns its result after committing.</summary>
    /// <param name="context">The context that owns the transaction.</param>
    /// <param name="operation">The database work to execute and save on each attempt.</param>
    /// <param name="cancellationToken">Cancellation for the operation and retry delays.</param>
    /// <param name="verifySucceeded">Optional database check for a write unique to this operation,
    /// used when the execution strategy cannot determine whether the commit succeeded.</param>
    public static async Task<TResult> ExecuteInTransactionAsync<TResult>(
        this DbContext context,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task<bool>>? verifySucceeded = null)
    {
        var strategy = context.Database.CreateExecutionStrategy();
        if (verifySucceeded is not null)
        {
            return await strategy.ExecuteInTransactionAsync(async token =>
            {
                context.ChangeTracker.Clear();
                return await operation(token);
            }, verifySucceeded, cancellationToken);
        }

        var outcome = await strategy.ExecuteAsync(async token =>
        {
            context.ChangeTracker.Clear();

            var committing = false;
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(token);
                var result = await operation(token);
                committing = true;
                await transaction.CommitAsync(token);
                return (Result: result, CommitFailure: (ExceptionDispatchInfo?)null);
            }
            catch (Exception exception) when (committing)
            {
                // Without a durable verification key, replaying could repeat committed writes.
                return (Result: default(TResult)!, CommitFailure: ExceptionDispatchInfo.Capture(exception));
            }
        }, cancellationToken);

        outcome.CommitFailure?.Throw();
        return outcome.Result;
    }
}

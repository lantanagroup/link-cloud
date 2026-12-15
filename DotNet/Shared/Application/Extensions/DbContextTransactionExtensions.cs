using System.Data;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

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
    /// See <see href="../../../../dev-docs/sql-retries.md">dev-docs/sql-retries.md</see>.
    /// </remarks>
    public static Task ExecuteInTransactionAsync(
        this DbContext context,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
        => context.ExecuteInTransactionAsync(operation, cancellationToken, isolationLevel: null);

    public static Task ExecuteInTransactionAsync(
        this DbContext context,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken,
        IsolationLevel? isolationLevel)
        => context.ExecuteInTransactionAsync(async token =>
        {
            await operation(token);
            return true;
        }, cancellationToken, isolationLevel: isolationLevel);

    /// <summary>Runs a database operation and returns its result after committing.</summary>
    /// <remarks>
    /// See <see href="../../../../dev-docs/sql-retries.md">dev-docs/sql-retries.md</see>
    /// for the retry contract.
    /// </remarks>
    /// <param name="context">The context that owns the transaction.</param>
    /// <param name="operation">The database work to execute and save on each attempt.</param>
    /// <param name="cancellationToken">Cancellation for the operation and retry delays.</param>
    /// <param name="verifySucceeded">Optional database check for a write unique to this operation,
    /// used when the execution strategy cannot determine whether the commit succeeded.</param>
    /// <param name="isolationLevel">Isolation level for each attempt. Null uses the provider default.</param>
    /// <exception cref="InvalidOperationException">The context already has an active transaction.</exception>
    public static async Task<TResult> ExecuteInTransactionAsync<TResult>(
        this DbContext context,
        Func<CancellationToken, Task<TResult>> operation,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task<bool>>? verifySucceeded = null,
        IsolationLevel? isolationLevel = null)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "ExecuteInTransactionAsync requires a DbContext without an active transaction. " +
                "Run the database work inside the existing transaction.");
        }

        var strategy = context.Database.CreateExecutionStrategy();
        if (verifySucceeded is not null)
        {
            return isolationLevel is { } level
                ? await strategy.ExecuteInTransactionAsync(ExecuteAttemptAsync, verifySucceeded, level, cancellationToken)
                : await strategy.ExecuteInTransactionAsync(ExecuteAttemptAsync, verifySucceeded, cancellationToken);

            Task<TResult> ExecuteAttemptAsync(CancellationToken token)
            {
                context.ChangeTracker.Clear();
                return operation(token);
            }
        }

        var outcome = await strategy.ExecuteAsync(async token =>
        {
            context.ChangeTracker.Clear();

            var committing = false;
            try
            {
                await using var transaction = isolationLevel is { } level
                    ? await context.Database.BeginTransactionAsync(level, token)
                    : await context.Database.BeginTransactionAsync(token);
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

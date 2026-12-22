using System.Data;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LantanaGroup.Link.Report.Services;

/// <summary>
/// A SQL Server application lock, so two manual retention runs cannot both see that no run is in progress. See
/// dev-docs/retention-check.md.
/// </summary>
/// <remarks>
/// The lock belongs to a transaction on a connection of its own, because the run commits several transactions
/// while it is held. The transaction writes nothing. SQL Server releases the lock when the transaction or its
/// connection ends, so a crashed instance never leaves it behind.
/// </remarks>
public class RetentionRunLock : IRetentionRunLock
{
    private const string Resource = "Report.ManualRetentionRun";
    private const int TimeoutMilliseconds = 5000;

    // What sp_getapplock returns when the wait runs out.
    private const int TimedOut = -1;

    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Creates the lock.
    /// </summary>
    public RetentionRunLock(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    }

    /// <inheritdoc />
    public async Task<IAsyncDisposable?> TryAcquireAsync(CancellationToken cancellationToken)
    {
        var scope = _scopeFactory.CreateAsyncScope();
        var acquired = false;

        try
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
            var result = await context.Database
                .CreateExecutionStrategy()
                .ExecuteAsync(token => AcquireAsync(context, token), cancellationToken);

            if (result == TimedOut)
            {
                return null;
            }

            if (result < 0)
            {
                throw new InvalidOperationException(
                    $"The manual retention run lock could not be taken. sp_getapplock returned {result}.");
            }

            acquired = true;
            return scope;
        }
        finally
        {
            // Disposing the scope disposes its context, which rolls back the transaction that owns the lock.
            if (!acquired)
            {
                await scope.DisposeAsync();
            }
        }
    }

    private static async Task<int> AcquireAsync(ReportDbContext context, CancellationToken cancellationToken)
    {
        var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.Transaction = transaction.GetDbTransaction();
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sp_getapplock
                    @Resource = @resource,
                    @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction',
                    @LockTimeout = @timeout,
                    @DbPrincipal = 'public';
                SELECT @result;
                """;
            AddParameter(command, "@resource", Resource);
            AddParameter(command, "@timeout", TimeoutMilliseconds);

            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
        }
        catch
        {
            // A retry of this method needs a context with no open transaction.
            await transaction.DisposeAsync();
            throw;
        }
    }

    private static void AddParameter(IDbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}

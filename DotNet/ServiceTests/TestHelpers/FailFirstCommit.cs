using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Task = System.Threading.Tasks.Task;

namespace ServiceTests.TestHelpers;

internal sealed class FailFirstCommit(bool beforeCommit) : DbTransactionInterceptor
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

using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Task = System.Threading.Tasks.Task;

namespace ServiceTests.TestHelpers;

internal sealed class FailFirstCommit(bool beforeCommit, Func<CancellationToken, Task>? beforeThrow = null) : DbTransactionInterceptor
{
    public int AttemptCount { get; private set; }

    public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
        TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        if (++AttemptCount == 1 && beforeCommit)
        {
            if (beforeThrow is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                await beforeThrow(cancellationToken);
            }
            throw new TimeoutException("The transaction did not commit.");
        }

        return result;
    }

    public override async Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (AttemptCount == 1 && !beforeCommit)
        {
            if (beforeThrow is not null)
                await beforeThrow(cancellationToken);
            throw new TimeoutException("The database committed before the client got an acknowledgement.");
        }
    }
}

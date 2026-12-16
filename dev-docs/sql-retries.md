# Retrying SQL transactions in .NET

Use [`DbContext.ExecuteInTransactionAsync`](../DotNet/Shared/Application/Extensions/DbContextTransactionExtensions.cs)
to run a group of EF Core writes as one unit of work. The context's execution strategy can replay the
whole delegate after a transient database failure. Each attempt opens a new transaction using the
requested isolation level or the provider default.

## Writing the delegate

- Use the context for this unit of work. The helper clears the change tracker before every attempt,
  including the first. Pass in IDs or input values, then query for current state, make changes, and
  call `SaveChangesAsync` inside the delegate. Pass the delegate's cancellation token to database calls.
- Keep the delegate limited to replayable database work. Fetch any external inputs before entering
  it. Publish Kafka messages and make other external writes only after the helper returns, since a SQL
  rollback cannot undo those effects.
- Let the outermost call own the transaction and its retries. The helper rejects a context that
  already has an active transaction before touching its tracked entities. To compose writes, call
  the underlying database methods inside the outer delegate.

## When the commit outcome is unknown

If the connection drops during commit, the write may already be durable. Without `verifySucceeded`,
the helper surfaces the commit error without replaying the delegate. If the operation can verify its
own write, pass a `verifySucceeded` callback that queries for a durable marker unique to this
operation, such as a client-generated ID written in the same transaction. Use a no-tracking query
so the callback checks persisted state.
See [EF Core's guidance on commit failures](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency#transaction-commit-failure-and-the-idempotency-issue).

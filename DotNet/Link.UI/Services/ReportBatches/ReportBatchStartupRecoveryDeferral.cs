using Automation.UI.Services;

namespace Link.UI.Services.ReportBatches;

public sealed class ReportBatchStartupRecoveryDeferral(
    IReportBatchStore batches,
    TimeProvider clock) : IScenarioStartupRecoveryDeferral
{
    public async Task<IReadOnlySet<Guid>> RunIdsToDeferAsync(CancellationToken cancellationToken)
    {
        var deferred = new HashSet<Guid>();
        var now = clock.GetUtcNow();
        foreach (var batch in await batches.ListActiveAsync(cancellationToken))
        {
            if (string.IsNullOrEmpty(batch.OwnerId) || batch.OwnerLeaseUntil is not DateTimeOffset until || until <= now)
                continue;

            foreach (var item in batch.Items)
            {
                if (item.RunId is Guid runId)
                    deferred.Add(runId);
            }
        }

        return deferred;
    }
}

using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace LantanaGroup.Link.Report.Jobs;

/// <summary>
/// Periodically recalculates each affected report schedule's status from its patient entries.
/// </summary>
/// <remarks>
/// Entry creation, terminal patient status changes, and reporting-period closure enqueue refresh
/// requests in the same transaction as their writes. Processing those requests in batches keeps
/// schedule recalculation off the Kafka listener's path. Only one instance runs across the Quartz cluster.
/// </remarks>
[DisallowConcurrentExecution]
public sealed class ReportScheduleStatusRollupJob(ReportDbContext dbContext, ILogger<ReportScheduleStatusRollupJob> logger) : IJob
{
    private const int MaxSchedulesPerRun = 10_000;
    private const int MaxQueueRowsPerRun = 40_000;
    private const int QueuePageSize = 10_000;
    private const int SchedulesPerTransaction = 250;
    private const int RequestIdsPerDelete = 1_000;

    public async Task Execute(IJobExecutionContext context)
    {
        var cancellationToken = context.CancellationToken;
        var requestsBySchedule = await ReadRequestsAsync(cancellationToken);

        foreach (var batch in requestsBySchedule.Chunk(SchedulesPerTransaction))
        {
            var requestIds = batch.SelectMany(schedule => schedule.Value);
            await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
            {
                var scheduleIds = batch.Select(schedule => schedule.Key).ToArray();
                await ReportScheduleStatusRollup.RefreshAsync(dbContext, scheduleIds, cancellationToken);

                // Acknowledge only captured IDs, so requests that arrive during the rollup are preserved.
                await DeleteRequestsAsync(requestIds.Take(RequestIdsPerDelete).ToArray(), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            // The rollup is durable. Delete the rest in separate statements to bound locks held
            // per transaction. If cleanup fails, the remaining IDs can safely trigger another rollup.
            foreach (var remainingIds in requestIds.Skip(RequestIdsPerDelete).Chunk(RequestIdsPerDelete))
            {
                await DeleteRequestsAsync(remainingIds, cancellationToken);
            }
        }

        if (requestsBySchedule.Count > 0)
        {
            logger.LogDebug("Processed {RequestCount} status refresh requests for {ScheduleCount} report schedules.",
                requestsBySchedule.Values.Sum(requestIds => requestIds.Count), requestsBySchedule.Count);
        }
    }

    private Task<int> DeleteRequestsAsync(long[] requestIds, CancellationToken cancellationToken) =>
        dbContext.ReportScheduleStatusRefreshRequest
            .Where(request => requestIds.Contains(request.Id))
            .ExecuteDeleteAsync(cancellationToken);

    private async Task<Dictionary<Guid, List<long>>> ReadRequestsAsync(CancellationToken cancellationToken)
    {
        var requestsBySchedule = new Dictionary<Guid, List<long>>();
        long lastRequestId = 0;

        // Page by queue ID so duplicates do not use schedule slots. Bound the raw rows separately
        // so a burst of duplicates cannot make the worker keep reading indefinitely.
        for (var rowsRead = 0; rowsRead < MaxQueueRowsPerRun; rowsRead += QueuePageSize)
        {
            var pageSize = Math.Min(QueuePageSize, MaxQueueRowsPerRun - rowsRead);
            var page = await dbContext.ReportScheduleStatusRefreshRequest
                .Where(request => request.Id > lastRequestId)
                .OrderBy(request => request.Id)
                .Select(request => new { request.Id, request.ReportScheduleId })
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            foreach (var request in page)
            {
                if (!requestsBySchedule.TryGetValue(request.ReportScheduleId, out var requestIds))
                {
                    if (requestsBySchedule.Count == MaxSchedulesPerRun)
                        return requestsBySchedule;

                    requestIds = [];
                    requestsBySchedule.Add(request.ReportScheduleId, requestIds);
                }

                requestIds.Add(request.Id);
            }

            if (page.Count < pageSize || requestsBySchedule.Count == MaxSchedulesPerRun)
                break;

            lastRequestId = page[^1].Id;
        }

        return requestsBySchedule;
    }
}

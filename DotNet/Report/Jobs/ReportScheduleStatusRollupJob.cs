using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace LantanaGroup.Link.Report.Jobs;

/// <summary>
/// Periodically recalculates each affected report schedule's status from its patient entries.
/// </summary>
/// <remarks>
/// Entry creation and terminal patient status changes enqueue refresh requests in the same transaction
/// as their writes. Processing those requests in batches keeps schedule recalculation off the Kafka
/// listener's path. Only one instance of this job runs at a time across the Quartz cluster.
/// </remarks>
[DisallowConcurrentExecution]
public sealed class ReportScheduleStatusRollupJob(ReportDbContext dbContext, ILogger<ReportScheduleStatusRollupJob> logger) : IJob
{
    private const int MaxRequestsPerRun = 10_000;
    private const int SchedulesPerTransaction = 250;
    private const int RequestIdsPerDelete = 1_000;

    public async Task Execute(IJobExecutionContext context)
    {
        var cancellationToken = context.CancellationToken;
        var requests = await dbContext.ReportScheduleStatusRefreshRequest
            .OrderBy(request => request.Id)
            .Select(request => new { request.Id, request.ReportScheduleId })
            .Take(MaxRequestsPerRun)
            .ToListAsync(cancellationToken);

        // A burst of patient completions can queue many requests for one schedule. Refresh it once per run.
        var schedules = requests.GroupBy(request => request.ReportScheduleId).ToArray();
        foreach (var batch in schedules.Chunk(SchedulesPerTransaction))
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var scheduleIds = batch.Select(schedule => schedule.Key).ToArray();
            await ReportScheduleStatusRollup.RefreshAsync(dbContext, scheduleIds, cancellationToken);

            // Commit the status and remove the captured requests together so a failed batch can be retried.
            // Requests inserted or committed after the read remain queued for a later run.
            foreach (var requestIds in batch.SelectMany(schedule => schedule.Select(request => request.Id)).Chunk(RequestIdsPerDelete))
            {
                await dbContext.ReportScheduleStatusRefreshRequest
                    .Where(request => requestIds.Contains(request.Id))
                    .ExecuteDeleteAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }

        if (requests.Count > 0)
        {
            logger.LogDebug("Processed {RequestCount} status refresh requests for {ScheduleCount} report schedules.",
                requests.Count, schedules.Length);
        }
    }
}

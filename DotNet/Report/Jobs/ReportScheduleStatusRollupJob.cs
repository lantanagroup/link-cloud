using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Domain;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace LantanaGroup.Link.Report.Jobs;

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

        var schedules = requests.GroupBy(request => request.ReportScheduleId).ToArray();
        foreach (var batch in schedules.Chunk(SchedulesPerTransaction))
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            var scheduleIds = batch.Select(schedule => schedule.Key).ToArray();
            await ReportScheduleStatusRollup.RefreshAsync(dbContext, scheduleIds, cancellationToken);

            // Acknowledge only the captured IDs. Requests inserted or committed during this run remain queued.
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

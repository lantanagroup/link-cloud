using LantanaGroup.Link.Shared.Application.Extensions.Quartz;
using Quartz;

namespace LantanaGroup.Link.Report.Jobs;

public sealed class ReportScheduleStatusRollupHostedService(ISchedulerFactory schedulerFactory) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var scheduler = await schedulerFactory.GetScheduler(cancellationToken);
        await CronJobReconciler.EnsureAsync(scheduler, new CronJobDefinition
        {
            JobKey = new JobKey(nameof(ReportScheduleStatusRollupJob), "Report"),
            JobType = typeof(ReportScheduleStatusRollupJob),
            Cron = "0/30 * * * * ?",
            TimeZone = TimeZoneInfo.Utc,
            RequestRecovery = true
        }, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

namespace LantanaGroup.Link.Report.Data.Entities;

public sealed class ReportScheduleStatusRefreshRequest
{
    public long Id { get; set; }

    // Queue writes do not lock the parent schedule for a foreign-key check. The job can drain requests for deleted schedules.
    public Guid ReportScheduleId { get; set; }
}

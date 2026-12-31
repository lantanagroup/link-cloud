using LantanaGroup.Link.MeasureEvalFirely.Messages;
using LantanaGroup.Link.Shared.Application.Models;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Messages;

public static class TestMessages
{
    public static ResourcesNormalizedValue Create(QueryType phase, string patientId = "patient", params string[] reportTrackingIds)
    {
        return new ResourcesNormalizedValue
        {
            PatientId = patientId,
            QueryType = phase.ToString(),
            CacheKey = "correlation",
            ReportableEvent = "Discharge",
            ScheduledReports = (reportTrackingIds.Length == 0 ? ["report"] : reportTrackingIds).Select(id => new ScheduledReport
            {
                ReportTypes = [ReferenceData.MeasureId],
                Frequency = Frequency.Monthly,
                StartDate = ReferenceData.PeriodStart,
                EndDate = ReferenceData.PeriodEnd,
                ReportTrackingId = id
            }).ToList()
        };
    }
}

namespace LantanaGroup.Link.Report.Models
{
    public class ReportEntrySummary
    {
        public Dictionary<string, int> ReportTypeCounts { get; set; } = new Dictionary<string, int>();
        public Dictionary<string, int> ReportingStatusCounts { get; set; } = new Dictionary<string, int>();
        public Dictionary<string, int> SubmissionStatusCounts { get; set; } = new Dictionary<string, int>();

        /// <summary>Counts entries with a recorded patient reporting status, grouped by status.</summary>
        public Dictionary<string, int> PatientReportingStatusCounts { get; set; } = new Dictionary<string, int>();
    }
}

namespace LantanaGroup.Link.MeasureEvalFirely.Data.Entities;

/// <summary>
/// One measure to evaluate for a patient within one scheduled report.
/// </summary>
public class PatientEvaluationReport
{
    public Guid Id { get; set; }

    public Guid StatusId { get; set; }

    /// <summary>Keeps the order of the message, which decides the order of evaluation.</summary>
    public int Position { get; set; }

    /// <summary>The measure id.</summary>
    public required string ReportType { get; set; }

    public DateTime StartDate { get; set; }

    public DateTime EndDate { get; set; }

    public required string Frequency { get; set; }

    public required string ReportTrackingId { get; set; }

    /// <summary>Null until the initial phase has evaluated the report.</summary>
    public bool? Reportable { get; set; }
}

namespace LantanaGroup.Link.MeasureEvalFirely.Data.Entities;

/// <summary>
/// The result of a patient's initial evaluation, kept so that the supplemental phase knows which reports to evaluate.
/// </summary>
public class PatientEvaluationStatus
{
    public Guid Id { get; set; }

    public required string FacilityId { get; set; }

    public required string CorrelationId { get; set; }

    public required string PatientId { get; set; }

    public required string ReportableEvent { get; set; }

    public DateTime CreatedDate { get; set; }

    public DateTime ModifiedDate { get; set; }

    public List<PatientEvaluationReport> Reports { get; set; } = [];
}

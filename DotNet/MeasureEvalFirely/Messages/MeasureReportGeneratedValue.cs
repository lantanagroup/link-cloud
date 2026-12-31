using System.Text.Json.Serialization;

namespace LantanaGroup.Link.MeasureEvalFirely.Messages;

/// <summary>
/// The value of MeasureReportGenerated, as MeasureEval writes it. The message has no key.
/// </summary>
public class MeasureReportGeneratedValue
{
    [JsonPropertyName("measureReportId")]
    public required string MeasureReportId { get; init; }

    [JsonPropertyName("facilityId")]
    public required string FacilityId { get; init; }

    [JsonPropertyName("reportTrackingId")]
    public required string ReportTrackingId { get; init; }

    [JsonPropertyName("patientId")]
    public required string PatientId { get; init; }

    [JsonPropertyName("reportType")]
    public required string ReportType { get; init; }

    /// <summary>Null for a patient who is not reportable: nothing is stored.</summary>
    [JsonPropertyName("measureReportURI")]
    public string? MeasureReportUri { get; init; }

    [JsonPropertyName("measureReportBlobName")]
    public string? MeasureReportBlobName { get; init; }

    [JsonPropertyName("reportable")]
    public required bool Reportable { get; init; }
}

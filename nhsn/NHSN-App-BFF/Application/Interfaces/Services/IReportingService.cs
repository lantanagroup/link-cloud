using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reporting;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// The reporting step: requesting an ad hoc report and reading back its results. Facility comes
/// from the token, so no method takes one.
/// </summary>
public interface IReportingService
{
    /// <summary>
    /// Requests an ad hoc report and returns it with a Pending status.
    /// </summary>
    /// <remarks>
    /// A report already in flight does not refuse a second one. An ad hoc report from this flow
    /// bypasses submission, and Link only reports a schedule complete once it has been submitted,
    /// so "still pending" is not a state that clears on its own — refusing on it would let the
    /// first test report block every one after it. The UI warns and allows.
    /// </remarks>
    Task<ReportSummary> RequestReportAsync(ReportRequest request, CancellationToken cancellationToken = default);

    /// <summary>Lists the current facility's reports, newest first, each with its measure mapping.</summary>
    Task<Paged<ReportDetail>> ListReportsAsync(int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>Reads one report's full detail, or null when Report has no schedule for that id.</summary>
    Task<ReportDetail?> GetReportAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>Reads the per-patient rows behind the Report Details patient table.</summary>
    Task<List<ReportPatientEntry>> GetReportPatientsAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>Reads the real evidence behind one patient's mapping indicators.</summary>
    Task<PatientMappingEvidence?> GetPatientMappingEvidenceAsync(string reportId, string patientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads every Location Org mapping DataAcquisition has recorded for the current facility --
    /// found and missing/unmatched alike -- for the Location Org evidence modal's client-side
    /// found/missing join against the Locations parsed from a patient's report.
    /// </summary>
    Task<List<LocationOrgMapping>> GetFacilityLocationOrgMappingsAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads the facility's configured query plan for the report's vendor.</summary>
    Task<QueryPlan?> GetQueryPlanAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>Reads DataAcquisition's acquisition log entries recorded for this report.</summary>
    Task<List<AcquisitionLogEntry>> GetAcquisitionLogsAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>Reads DataAcquisition's own summary counts for this report, for the export action.</summary>
    Task<AcquisitionReportSummary?> GetAcquisitionSummaryAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Downloads the real report Report generated and stored for one patient's report type -- the
    /// per-measure report when one exists, falling back to the patient's whole aggregate report --
    /// or null when Report has no entry, no report blob recorded, or the blob itself is missing.
    /// </summary>
    Task<PatientReportDownload?> GetPatientReportDownloadAsync(string reportId, string patientId, string reportType, CancellationToken cancellationToken = default);

    /// <summary>
    /// The most recently recorded report-accuracy acknowledgement for this report, or null when
    /// none has been recorded yet.
    /// </summary>
    Task<bool?> GetReportAccuracyAcknowledgementAsync(string reportId, CancellationToken cancellationToken = default);

    /// <summary>Records whether this report's accuracy is acknowledged. Append-only -- a new attestation row, never an edit of a prior one.</summary>
    Task RecordReportAccuracyAcknowledgementAsync(string reportId, bool accepted, string statementKey, CancellationToken cancellationToken = default);

    /// <summary>Reads Validation's real per-patient FHIR validation issues for this report, categorized.</summary>
    Task<IReadOnlyList<PreQualIssue>> GetPatientPreQualResultsAsync(string reportId, string patientId, CancellationToken cancellationToken = default);

    /// <summary>Reads the current facility's 6-month reporting-plan look-ahead, one row per month.</summary>
    Task<ReportingPlan> GetReportingPlanAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads the current facility's reporting-plan measures that MeasureEval can evaluate; empty when none.</summary>
    Task<IReadOnlyList<AvailableMeasure>> GetAvailableMeasuresAsync(CancellationToken cancellationToken = default);
}

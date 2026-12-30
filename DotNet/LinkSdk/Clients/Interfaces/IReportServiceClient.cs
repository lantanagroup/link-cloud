using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;

namespace LantanaGroup.Link.Sdk.Clients;

public interface IReportServiceClient
{
    // --- Schedules ---
    Task<LinkApiResponse<ReportScheduleApiModel>> GetScheduleAsync(string reportId, CancellationToken cancellationToken = default, bool includeDeleted = false);
    Task<LinkApiResponse<List<ReportScheduleApiModel>>> GetSchedulesByFacilityAsync(string facilityId, bool? active = null, bool blocking = false, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<PagedConfigModel<ReportScheduleApiModel>>> SearchSchedulesAsync(string reportId, CancellationToken cancellationToken = default, bool stuck = false);

    /// <summary>
    /// Paged schedule search used by a facility's report list:
    /// <c>GET /api/schedules/search</c>.
    /// </summary>
    Task<LinkApiResponse<PagedConfigModel<ReportScheduleApiModel>>> SearchFacilitySchedulesAsync(
        ReportScheduleSearch query,
        CancellationToken cancellationToken = default);

    /// <summary>Status totals and created-per-day counts: <c>POST /api/schedules/counts</c>.</summary>
    Task<LinkApiResponse<ReportActivityCounts>> GetActivityCountsAsync(
        ReportActivityCountRequest request,
        CancellationToken cancellationToken = default);
    Task<LinkApiResponse<PagedConfigModel<ReportSummaryApiModel>>> GetReportSummariesAsync(string? facilityId = null, LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus? status = null, string? sortBy = null, SortOrder? sortOrder = null, int pageSize = 10, int pageNumber = 1, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<ReportSummaryApiModel>> GetReportSummaryAsync(string reportScheduleId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> SoftDeleteScheduleAsync(string reportId, CancellationToken cancellationToken = default, bool allowInProgress = false);
    Task<LinkApiResponse> RestoreScheduleAsync(string reportId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Soft deletes (<paramref name="deleted"/> true) or restores the report schedules of a facility. A delete is
    /// refused with 409 while a report is in progress or has no report status. With
    /// <paramref name="allowInProgress"/>, reports in progress are deleted as well and stored as Canceled: use it
    /// only to tear down a facility whose pipeline has already been stopped.
    /// </summary>
    Task<LinkApiResponse> SetReportsDeletedStatusForFacilityAsync(string facilityId, bool deleted, CancellationToken cancellationToken = default, bool allowInProgress = false);

    /// <summary>
    /// Generates a schedule's manifest on demand (<c>GET /schedules/{id}/manifest</c>). Nothing is
    /// uploaded or submitted. Patients still in flight are included and flagged in the manifest's
    /// OperationOutcome.
    /// </summary>
    /// <param name="reportScheduleId">The report schedule id.</param>
    /// <param name="format">NDJSON (the default) or a FHIR JSON Bundle.</param>
    /// <param name="force">Generate even though the reporting period has not closed; otherwise that is a 409.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// The manifest as text, exactly as the service sent it: NDJSON lines or a Bundle document, as
    /// <see cref="LinkApiResponse{T}.ContentType"/> reports. It is not deserialized, because this
    /// client's JSON settings cannot read FHIR and NDJSON is not a single JSON document. Parse it with
    /// the FHIR serializer if you need resources. On failure, <see cref="LinkApiResponse{T}.RawBody"/>
    /// holds the Problem Details.
    /// </returns>
    Task<LinkApiResponse<string>> GetScheduleManifestAsync(string reportScheduleId, ReportManifestFormat format = ReportManifestFormat.Ndjson, bool force = false, CancellationToken cancellationToken = default);

    // --- Entries ---
    Task<LinkApiResponse<ReportEntryApiModel>> GetEntryByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportEntryApiModel>>> GetEntriesByScheduleAsync(string reportId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportEntryApiModel>>> GetEntriesByPatientAsync(string patientId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<int>> GetEntryCountByScheduleAsync(string reportScheduleId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<ReportEntrySummaryApiModel>> GetEntrySummaryByScheduleAsync(string reportScheduleId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Gets one patient's entry within a schedule, including the evidence behind its mapping indicators.
    /// </summary>
    Task<LinkApiResponse<ReportEntryDetailApiModel>> GetEntryByScheduleAndPatientAsync(string reportScheduleId, string patientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Searches report entries, returning the mapping indicators alongside the reporting and submission
    /// status for each patient. This is the operation behind the report detail patient table.
    /// </summary>
    /// <remarks>
    /// Carries no mapping detail -- call <see cref="GetEntryByScheduleAndPatientAsync"/> for the counts and
    /// the unmapped codes behind a single patient's indicator.
    /// </remarks>
    Task<LinkApiResponse<PagedConfigModel<ReportEntryApiModel>>> SearchEntriesAsync(
        string? facilityId = null,
        string? patientId = null,
        string? reportScheduleId = null,
        string? reportType = null,
        string? sortBy = null,
        int pageSize = 10,
        int pageNumber = 1,
        SortOrder? sortOrder = null,
        CancellationToken cancellationToken = default,
        IReadOnlyList<PatientReportingStatus>? patientReportingStatuses = null);

    // --- Resources ---
    Task<LinkApiResponse<ReportResourceApiModel>> GetResourceByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportResourceApiModel>>> GetResourcesByScheduleAsync(string reportScheduleId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportResourceApiModel>>> GetResourcesByScheduleAndPatientAsync(string reportScheduleId, string patientId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportResourceApiModel>>> GetResourcesByPatientAsync(string patientId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<PagedConfigModel<ReportResourceApiModel>>> SearchResourcesAsync(string facilityId, string reportId, int pageSize = 5000, int pageNumber = 1, CancellationToken cancellationToken = default);

    // --- Populations ---
    Task<LinkApiResponse<ReportPopulationApiModel>> GetPopulationByIdAsync(string id, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<ReportPopulationApiModel>>> GetPopulationsByScheduleAsync(string reportId, string? reportType = null, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<int>> GetInitialPopulationCountAsync(string reportScheduleId, CancellationToken cancellationToken = default);

    // --- Retention ---

    /// <summary>
    /// Starts a retention run, which permanently deletes the clinical data of every report past the window:
    /// <c>POST /api/report/retention-runs</c>.
    /// </summary>
    /// <param name="window">One ISO-8601 value such as P3M or P90D. Null uses the configured window.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>
    /// 201 when a run started, or 200 with no run id when no report was eligible. 409 when another run is in
    /// progress; <see cref="LinkApiResponse{T}.RawBody"/> then holds the Problem Details.
    /// </returns>
    Task<LinkApiResponse<RetentionRunStartedApiModel>> StartRetentionRunAsync(
        string? window = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a page of retention runs, newest first: <c>GET /api/report/retention-runs</c>.
    /// </summary>
    Task<LinkApiResponse<PagedConfigModel<RetentionRunApiModel>>> GetRetentionRunsAsync(
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets one retention run with its cleanups and what each service answered:
    /// <c>GET /api/report/retention-runs/{runId}</c>.
    /// </summary>
    Task<LinkApiResponse<RetentionRunDetailApiModel>> GetRetentionRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the configured retention window and the limits on a requested one:
    /// <c>GET /api/report/retention-settings</c>.
    /// </summary>
    Task<LinkApiResponse<RetentionSettingsApiModel>> GetRetentionSettingsAsync(
        CancellationToken cancellationToken = default);
}

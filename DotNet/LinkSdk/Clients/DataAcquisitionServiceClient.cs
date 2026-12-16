using System.Text;
using System.Text.Json;
using Flurl.Http;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.DataAcquisition;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Sdk.Clients;

public class DataAcquisitionServiceClient : LinkApiClientBase, IDataAcquisitionServiceClient
{
    public DataAcquisitionServiceClient(
        IOptions<ServiceRegistry> serviceRegistry,
        IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> bearerOptions,
        IOptions<LinkTokenServiceSettings> tokenServiceSettings,
        ICreateSystemToken tokenService)
        : base(
            serviceRegistry.Value.DataAcquisitionServiceApiUrl
                ?? throw new InvalidOperationException("DataAcquisition service URL is not configured in ServiceRegistry."),
            bearerOptions, tokenServiceSettings, tokenService)
    { }

    /// <summary>Sends this client's calls through Admin.BFF with the same relative paths.</summary>
    public DataAcquisitionServiceClient(
        AdminBffRoute route,
        IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> bearerOptions,
        IOptions<LinkTokenServiceSettings> tokenServiceSettings,
        ICreateSystemToken tokenService)
        : base(route, bearerOptions, tokenServiceSettings, tokenService)
    { }

    public Task<LinkApiResponse> GetFhirQueryConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateFhirQueryConfigurationAsync(
        CreateFhirQueryConfigurationRequestApiModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/fhirQueryConfiguration")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateFhirQueryConfigurationAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/fhirQueryConfiguration")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteFhirQueryConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration")
            .DeleteAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Saves/updates the FHIR server connection settings (base URL, max concurrent requests,
    /// min/max pull time, max retries): <c>PUT /api/data-acquisition/fhirQueryConfiguration</c>. The facility id
    /// travels in the request body, matching <c>CreateFhirQueryConfigurationAsync</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateFhirQueryConfigurationAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/fhirQueryConfiguration")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    /// <summary>
    /// Reads the generic OAuth configuration of a facility whose EHR vendor is "Other":
    /// <c>GET /api/data-acquisition/facilities/{facilityId}/fhir-authentication-configuration</c>.
    /// Returns 404 when the facility has no such configuration. The client secret is never returned;
    /// <c>clientSecretStored</c> reports whether one is held.
    /// </summary>
    public Task<LinkApiResponse> GetFhirAuthenticationConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/facilities/{facilityId}/fhir-authentication-configuration")
            .GetAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Creates or replaces the generic OAuth configuration of a facility whose EHR vendor is "Other":
    /// <c>PUT /api/data-acquisition/facilities/{facilityId}/fhir-authentication-configuration</c>.
    /// Omit the client secret to keep the one already stored.
    /// </summary>
    public Task<LinkApiResponse> UpdateFhirAuthenticationConfigurationAsync(
        string facilityId,
        object request,
        CancellationToken cancellationToken = default) =>
        // The body carries the OAuth client secret, so it must not be copied into LinkApiResponse.RequestBody
        SendAsync(() => Request($"data-acquisition/facilities/{facilityId}/fhir-authentication-configuration")
            .PutJsonAsync(request, cancellationToken: cancellationToken),
            captureRequestBody: false);

    /// <summary>
    /// Facility-scoped FHIR connection probe, run once a facility's FHIR configuration has been
    /// saved: <c>GET /api/data-acquisition/connectionValidation/{facilityId}/$validate</c>.
    /// </summary>
    public Task<LinkApiResponse> ValidateFacilityConnectionAsync(
        string facilityId,
        string? patientId = null,
        string? patientIdentifier = null,
        string? measureId = null,
        DateTime? start = null,
        DateTime? end = null,
        CancellationToken cancellationToken = default)
    {
        var request = Request($"data-acquisition/connectionValidation/{facilityId}/$validate");
        if (!string.IsNullOrWhiteSpace(patientId)) request = request.SetQueryParam("patientId", patientId);
        if (!string.IsNullOrWhiteSpace(patientIdentifier)) request = request.SetQueryParam("patientIdentifier", patientIdentifier);
        if (!string.IsNullOrWhiteSpace(measureId)) request = request.SetQueryParam("measureId", measureId);
        if (start.HasValue) request = request.SetQueryParam("start", start.Value.ToString("o"));
        if (end.HasValue) request = request.SetQueryParam("end", end.Value.ToString("o"));
        return SendAsync(() => request.GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse> GetFhirListConfigurationAsync(
        string facilityId,
        bool includePatients = false,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryList")
            .SetQueryParam("includePatients", includePatients ? "true" : null)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateFhirListConfigurationAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/fhirQueryList")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    /// <summary>
    /// Saves/updates the Epic patient-list configurations (Admit/Discharge x timeframe):
    /// <c>PUT /api/data-acquisition/fhirQueryList</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateFhirListConfigurationAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/fhirQueryList")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteFhirListConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryList")
            .DeleteAsync(cancellationToken: cancellationToken));

    // Data Acquisition does not serve the two routes below yet: no request is sent.
    public Task<LinkApiResponse> GetFhirListPatientsAsync(
        string facilityId,
        string status,
        string timeFrame,
        int? pageNumber = null,
        int? pageSize = null,
        bool all = false,
        CancellationToken cancellationToken = default) =>
        LinkApiNotImplemented.Response("GET", $"data-acquisition/{facilityId}/fhirQueryList/lists/{status}/{timeFrame}/patients");

    public Task<LinkApiResponse> GetFhirListSummariesAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        LinkApiNotImplemented.Response("GET", $"data-acquisition/{facilityId}/fhirQueryList/lists/summary");

    public Task<LinkApiResponse> GetQueryPlanAsync(
        string facilityId,
        string type,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/QueryPlan")
            .SetQueryParam("type", type)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateQueryPlanAsync(
        string facilityId,
        CreateQueryPlanRequestApiModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/QueryPlan")
            .WithHeader("Content-Type", "application/json")
            .SendStringAsync(HttpMethod.Post,
                Newtonsoft.Json.JsonConvert.SerializeObject(request),
                cancellationToken: cancellationToken));

    /// <summary>
    /// Saves/updates the pre-configured per-vendor query plan required before a report can be
    /// generated: <c>PUT /api/data-acquisition/{facilityId}/QueryPlan</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateQueryPlanAsync(
        string facilityId,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/QueryPlan")
            .WithHeader("Content-Type", "application/json")
            .SendStringAsync(HttpMethod.Put,
                Newtonsoft.Json.JsonConvert.SerializeObject(request),
                cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteQueryPlanAsync(
        string facilityId,
        string type,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/QueryPlan")
            .SetQueryParam("type", type)
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SoftDeleteLogsByFacilityAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/facility/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<DataAcquisitionLogApiModel>>> SearchAcquisitionLogsAsync(
        string facilityId,
        string reportId,
        int pageSize = 100,
        int pageNumber = 1,
        string sortBy = "Id",
        string sortOrder = "Ascending",
        string? searchTerm = null,
        CancellationToken cancellationToken = default,
        string? patientId = null) =>
        SendAsync<PagedConfigModel<DataAcquisitionLogApiModel>>(() => Request("data-acquisition/acquisition-logs")
            .SetQueryParam("facilityId", facilityId)
            .SetQueryParam("reportId", reportId)
            .SetQueryParam("pageSize", pageSize)
            .SetQueryParam("pageNumber", pageNumber)
            .SetQueryParam("sortBy", sortBy)
            .SetQueryParam("sortOrder", sortOrder)
            .SetQueryParam("searchTerm", string.IsNullOrWhiteSpace(searchTerm) ? null : searchTerm)
            .SetQueryParam("patientId", string.IsNullOrWhiteSpace(patientId) ? null : patientId)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<DataAcquisitionLogSummaryApiModel>>> SearchAcquisitionLogsAsync(
        AcquisitionLogQuery query,
        CancellationToken cancellationToken = default)
    {
        query ??= new AcquisitionLogQuery();
        return SendAsync<PagedConfigModel<DataAcquisitionLogSummaryApiModel>>(() =>
        {
            var request = Request("data-acquisition/acquisition-logs")
                .SetQueryParam("pageSize", query.PageSize)
                .SetQueryParam("pageNumber", query.PageNumber)
                .SetQueryParam("sortBy", string.IsNullOrWhiteSpace(query.SortBy) ? "ExecutionDate" : query.SortBy)
                .SetQueryParam("sortOrder", string.IsNullOrWhiteSpace(query.SortOrder) ? "Descending" : query.SortOrder);
            request = Text(request, "facilityId", query.FacilityId);
            request = Text(request, "reportId", query.ReportId);
            request = Text(request, "patientId", query.PatientId);
            request = Text(request, "resourceId", query.ResourceId);
            request = Text(request, "resourceType", query.ResourceType);
            request = Text(request, "queryPhase", query.QueryPhase);
            request = Text(request, "queryType", query.QueryType);
            request = Text(request, "priority", query.Priority);
            request = Text(request, "searchTerm", query.SearchTerm);
            if (query.IncludeDeleted)
                request = request.SetQueryParam("includeDeleted", true);
            if (query.CreatedBefore is DateTime created)
                request = request.SetQueryParam("createdBefore", AsUtc(created).ToString("o"));
            if (query.Statuses is not null)
            {
                foreach (var status in query.Statuses)
                {
                    if (!string.IsNullOrWhiteSpace(status))
                        request.Url.QueryParams.Add("statuses", status);
                }
            }

            return request.GetAsync(cancellationToken: cancellationToken);
        });
    }

    public Task<LinkApiResponse<AcquisitionActivityCounts>> GetActivityCountsAsync(
        AcquisitionActivityCountRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<AcquisitionActivityCounts>(() => Request("data-acquisition/acquisition-logs/counts")
            .PostJsonAsync(request ?? new AcquisitionActivityCountRequest(), cancellationToken: cancellationToken));

    public Task<LinkApiResponse<DataAcquisitionLogApiModel>> GetAcquisitionLogByIdAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        SendAsync<DataAcquisitionLogApiModel>(() => Request($"data-acquisition/acquisition-logs/{id}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<string>>> GetAcquisitionLogNotesAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<string>>(() => Request($"data-acquisition/acquisition-logs/{id}/notes")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<DataAcquisitionLogStatusStatisticsApiModel>> GetReportStatusCountsAsync(
        string reportId,
        CancellationToken cancellationToken = default,
        string? patientId = null) =>
        SendAsync<DataAcquisitionLogStatusStatisticsApiModel>(() =>
        {
            var request = Request($"data-acquisition/acquisition-logs/report/{reportId}/status-counts");
            if (!string.IsNullOrWhiteSpace(patientId))
                request = request.SetQueryParam("patientId", patientId);
            return request.GetAsync(cancellationToken: cancellationToken);
        });

    public Task<LinkApiResponse> GetReportStatisticsAsync(
        string reportId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/report/{reportId}/statistics")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<DataAcquisitionReportSummaryApiModel>> GetReportSummaryAsync(
        string reportId,
        CancellationToken cancellationToken = default) =>
        SendAsync<DataAcquisitionReportSummaryApiModel>(() => Request($"data-acquisition/acquisition-logs/report/{reportId}/summary")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<string>>> GetAcquiredResourceIdsForReportAsync(
        string facilityId,
        string reportId,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<string>>(() => Request($"data-acquisition/acquisition-logs/report/{reportId}/acquired-resource-ids")
            .SetQueryParam("facilityId", facilityId)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<AcquiredResourceCountByPatientApiModel>>> GetAcquiredResourceCountsByPatientAsync(
        string? facilityId,
        string reportId,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<AcquiredResourceCountByPatientApiModel>>(() =>
        {
            var request = Request($"data-acquisition/acquisition-logs/report/{reportId}/acquired-resource-counts-by-patient");
            if (!string.IsNullOrWhiteSpace(facilityId))
                request = request.SetQueryParam("facilityId", facilityId);
            return request.GetAsync(cancellationToken: cancellationToken);
        });

    public Task<LinkApiResponse<PagedConfigModel<ReferenceResourceApiModel>>> GetReferenceResourcesForLogAsync(
        long logId,
        int pageSize = 100,
        int pageNumber = 1,
        CancellationToken cancellationToken = default) =>
        SendAsync<PagedConfigModel<ReferenceResourceApiModel>>(() => Request($"data-acquisition/acquisition-logs/{logId}/reference-resources")
            .SetQueryParam("pageSize", pageSize)
            .SetQueryParam("pageNumber", pageNumber)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> ProcessAcquisitionLogAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/{id}/process")
            .PostJsonAsync(id, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> ProcessAcquisitionLogsBulkAsync(
        List<long> ids,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/acquisition-logs/process-bulk")
            .PostJsonAsync(ids, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<DataAcquisitionBulkActionResultApiModel>> CancelAcquisitionLogsBulkAsync(
        List<long> ids,
        int minAgeHours = 24,
        CancellationToken cancellationToken = default) =>
        SendAsync<DataAcquisitionBulkActionResultApiModel>(() => Request("data-acquisition/acquisition-logs/cancel-bulk")
            .SetQueryParam("minAgeHours", minAgeHours)
            .PostJsonAsync(ids, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> ProcessAcquisitionLogsByFilterAsync(
        object filter,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/acquisition-logs/process-by-filter")
            .PostJsonAsync(filter, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<DataAcquisitionBulkActionResultApiModel>> CancelAcquisitionLogsByFilterAsync(
        object filter,
        int minAgeHours = 24,
        CancellationToken cancellationToken = default) =>
        SendAsync<DataAcquisitionBulkActionResultApiModel>(() => Request("data-acquisition/acquisition-logs/cancel-by-filter")
            .SetQueryParam("minAgeHours", minAgeHours)
            .PostJsonAsync(filter, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteAcquisitionLogAsync(
        long id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/{id}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SoftDeleteLogsByReportTrackingIdAsync(
        string reportTrackingId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/report/{reportTrackingId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> RestoreLogsByReportTrackingIdAsync(
        string reportTrackingId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/report/{reportTrackingId}/restore")
            .PatchJsonAsync(new { }, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> RestoreLogsByFacilityAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/facility/{facilityId}/restore")
            .PatchJsonAsync(new { }, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<OrganizationLocationConfigurationApiModel>>> GetOrganizationLocationConfigurationsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<OrganizationLocationConfigurationApiModel>>(() => Request($"data-acquisition/location-config/facility/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<OrganizationLocationConfigurationApiModel>> CreateOrganizationLocationConfigurationAsync(
        string facilityId,
        CreateOrganizationLocationConfigurationApiModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<OrganizationLocationConfigurationApiModel>(() => Request($"data-acquisition/location-config/facility/{facilityId}")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteOrganizationLocationConfigurationsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-config/facility/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<OrganizationLocationMappingApiModel>>> GetOrganizationLocationMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<OrganizationLocationMappingApiModel>>(() => Request($"data-acquisition/location-mappings/facility/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<EncounterMappingApiModel>>> GetEncounterMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<EncounterMappingApiModel>>(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<OrganizationLocationMappingApiModel>>> SearchOrganizationLocationMappingsAsync(
        string facilityId,
        string? locationId = null,
        string? locationName = null,
        string? locationAlias = null,
        string? partOfValue = null,
        bool? isOrgLocation = null,
        bool? isActive = null,
        string? sortBy = null,
        SortOrder? sortOrder = null,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default) =>
        SendAsync<PagedConfigModel<OrganizationLocationMappingApiModel>>(() =>
            Request($"data-acquisition/location-mappings/facility/{facilityId}/search")
                .SetQueryParam("pageSize", pageSize)
                .SetQueryParam("pageNumber", pageNumber)
                .SetQueryParam("LocationId", locationId)
                .SetQueryParam("LocationName", locationName)
                .SetQueryParam("LocationAlias", locationAlias)
                .SetQueryParam("PartOfValue", partOfValue)
                .SetQueryParam("IsOrgLocation", isOrgLocation)
                .SetQueryParam("IsActive", isActive)
                .SetQueryParam("sortBy", sortBy)
                .SetQueryParam("sortOrder", sortOrder?.ToString())
                .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<EncounterMappingApiModel>>> SearchEncounterMappingsAsync(
        string facilityId,
        string? encounterId = null,
        string? patientId = null,
        bool? mappedToOrg = null,
        string? sortBy = null,
        SortOrder? sortOrder = null,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default) =>
        SendAsync<PagedConfigModel<EncounterMappingApiModel>>(() =>
            Request($"data-acquisition/encounter-mappings/facilities/{facilityId}/search")
                .SetQueryParam("pageSize", pageSize)
                .SetQueryParam("pageNumber", pageNumber)
                .SetQueryParam("EncounterId", encounterId)
                .SetQueryParam("PatientId", patientId)
                .SetQueryParam("MappedToOrg", mappedToOrg)
                .SetQueryParam("sortBy", sortBy)
                .SetQueryParam("sortOrder", sortOrder?.ToString())
                .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<FhirServerConnectionResult>> ValidateFhirServerConnectionAsync(
        string fhirServerUrl,
        CancellationToken cancellationToken = default) =>
        SendAsync<FhirServerConnectionResult>(() => Request("data-acquisition/connectionValidation/$validate")
            .SetQueryParam("fhirServerUrl", fhirServerUrl)
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<SftpTestConnectionResultApiModel>> TestSftpConnectionAsync(
        SftpTestConnectionRequestApiModel request,
        bool includeFileContent = false,
        CancellationToken cancellationToken = default) =>
        // The body carries the SFTP password, so it must not be copied into LinkApiResponse.RequestBody
        SendAsync<SftpTestConnectionResultApiModel>(() => Request("data-acquisition/sftp-configurations/test-connection")
            .SetQueryParam("includeFileContent", includeFileContent ? "true" : "false")
            .PostJsonAsync(request, cancellationToken: cancellationToken),
            captureRequestBody: false);

    // ----- Organization location configuration (update) -----

    /// <summary>
    /// Saves/updates the organization location configuration (Managing Org / Location Identifier /
    /// Custom FHIR Path selection) for a facility: <c>PUT /api/data-acquisition/location-config/facility/{facilityId}</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateOrganizationLocationConfigurationAsync(
        string facilityId,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-config/facility/{facilityId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> UpdateOrganizationLocationConfigurationByIdAsync(
        int id,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-config/{id}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteOrganizationLocationConfigurationByIdAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-config/{id}")
            .DeleteAsync(cancellationToken: cancellationToken));

    // ----- Organization location mappings -----

    public Task<LinkApiResponse<OrganizationLocationMappingApiModel>> GetOrganizationLocationMappingAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        SendAsync<OrganizationLocationMappingApiModel>(() => Request($"data-acquisition/location-mappings/{id}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteOrganizationLocationMappingAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-mappings/{id}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteOrganizationLocationMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-mappings/facility/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteEncounterMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Saves the resolved organization/location mapping (including a Cerner "Site" search result):
    /// <c>PUT /api/data-acquisition/location-mappings/{id}</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateOrganizationLocationMappingAsync(
        int id,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-mappings/{id}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    // ----- sFTP acquisition configuration (Cerner) -----

    public Task<LinkApiResponse> GetSftpConfigurationByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/sftp-configurations/{id}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetOrganizationSftpConfigurationAsync(
        string organizationId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateSftpConfigurationAsync(
        string organizationId,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> UpdateSftpConfigurationAsync(
        string organizationId,
        string configurationId,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations/{configurationId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteSftpConfigurationAsync(
        string organizationId,
        string configurationId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations/{configurationId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Saves the write-only sFTP credentials for an organization (never read back once saved):
    /// <c>PUT /api/data-acquisition/{organizationId}/sftp-configurations/credentials</c>.
    /// </summary>
    public Task<LinkApiResponse> UpdateSftpCredentialsAsync(
        string organizationId,
        object credentials,
        CancellationToken cancellationToken = default) =>
        // The body carries the SFTP password, so it must not be copied into LinkApiResponse.RequestBody
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations/credentials")
            .PutJsonAsync(credentials, cancellationToken: cancellationToken),
            captureRequestBody: false);

    public Task<LinkApiResponse> DeleteSftpCredentialsAsync(
        string organizationId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations/credentials")
            .DeleteAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Reads whether sFTP credentials already exist for an organization, without exposing the
    /// values: <c>GET /api/data-acquisition/{organizationId}/sftp-configurations/credentials/status</c>.
    /// </summary>
    public Task<LinkApiResponse> GetSftpCredentialStatusAsync(
        string organizationId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{organizationId}/sftp-configurations/credentials/status")
            .GetAsync(cancellationToken: cancellationToken));

    /// <summary>
    /// Tests the connection against the saved sFTP configuration:
    /// <c>POST /api/data-acquisition/{organizationId}/sftp-configurations/test-connection</c>.
    /// </summary>
    public Task<LinkApiResponse<SftpTestConnectionResultApiModel>> TestSavedSftpConnectionAsync(
        string organizationId,
        CancellationToken cancellationToken = default) =>
        SendAsync<SftpTestConnectionResultApiModel>(() => Request($"data-acquisition/{organizationId}/sftp-configurations/test-connection")
            .PostJsonAsync(new { }, cancellationToken: cancellationToken));

    /// <summary>Reads one sFTP acquisition log: <c>GET /api/data-acquisition/sftp-logs/{logId}</c>.</summary>
    public Task<LinkApiResponse<SftpLogApiModel>> GetSftpLogAsync(
        string logId,
        CancellationToken cancellationToken = default) =>
        SendAsync<SftpLogApiModel>(() => Request($"data-acquisition/sftp-logs/{logId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> ResetSftpLogAsync(
        string logId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/sftp-logs/{logId}/reset")
            .PostJsonAsync(new { }, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<SftpLogApiModel>>> SearchSftpAcquisitionLogsAsync(
        string? facilityId = null,
        string? status = null,
        string? acquisitionType = null,
        string? subType = null,
        int pageNumber = 1,
        int pageSize = 10,
        string? sortBy = null,
        string? sortOrder = null,
        CancellationToken cancellationToken = default) =>
        SendAsync<PagedConfigModel<SftpLogApiModel>>(() =>
            SftpSearch(facilityId, status, acquisitionType, subType, pageNumber, pageSize, sortBy, sortOrder, includeDeleted: null)
                .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchSftpLogsAsync(
        string? facilityId = null,
        string? status = null,
        string? acquisitionType = null,
        string? subType = null,
        int pageNumber = 1,
        int pageSize = 10,
        string? sortBy = null,
        string? sortOrder = null,
        bool? includeDeleted = null,
        CancellationToken cancellationToken = default)
    {
        var request = Request("data-acquisition/sftp-logs")
            .SetQueryParam("pageNumber", pageNumber)
            .SetQueryParam("pageSize", pageSize);
        if (!string.IsNullOrWhiteSpace(facilityId)) request = request.SetQueryParam("facilityId", facilityId);
        if (!string.IsNullOrWhiteSpace(status)) request = request.SetQueryParam("status", status);
        if (!string.IsNullOrWhiteSpace(acquisitionType)) request = request.SetQueryParam("acquisitionType", acquisitionType);
        if (!string.IsNullOrWhiteSpace(subType)) request = request.SetQueryParam("subType", subType);
        if (!string.IsNullOrWhiteSpace(sortBy)) request = request.SetQueryParam("sortBy", sortBy);
        if (!string.IsNullOrWhiteSpace(sortOrder)) request = request.SetQueryParam("sortOrder", sortOrder);
        if (includeDeleted.HasValue) request = request.SetQueryParam("includeDeleted", includeDeleted.Value);
        return SendAsync(() => request.GetAsync(cancellationToken: cancellationToken));
    }

    /// <summary>
    /// Records an sFTP acquisition log: <c>POST /api/data-acquisition/sftp-logs</c>.
    /// </summary>
    public Task<LinkApiResponse> CreateSftpLogAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/sftp-logs")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteAllQueryPlansAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/QueryPlan/All")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<OrganizationLocationConfigurationApiModel>> GetOrganizationLocationConfigurationByIdAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        SendAsync<OrganizationLocationConfigurationApiModel>(() => Request($"data-acquisition/location-config/{id}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchOrganizationLocationConfigurationsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-config/facility/{facilityId}/search")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchOrganizationLocationMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-mappings/facility/{facilityId}/search")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteOrganizationLocationMappingsByFacilityAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/location-mappings/facility/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetEncounterMappingByIdAsync(
        int id,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/{id}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetEncounterMappingByEncounterAsync(
        string facilityId,
        string encounterId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}/encounters/{encounterId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetEncounterMappingsByPatientAsync(
        string facilityId,
        string patientId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}/patients/{patientId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchEncounterMappingsAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}/search")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> UpdateEncounterMappingAsync(
        int id,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/{id}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> UpdateEncounterMappingByEncounterAsync(
        string facilityId,
        string encounterId,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/encounter-mappings/facilities/{facilityId}/encounters/{encounterId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateEncounterMappingAsync(
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request("data-acquisition/encounter-mappings")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchAcquisitionLogsByFacilityAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/facility/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchAcquisitionLogsByPatientAsync(
        string facilityId,
        string patientId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/facility/{facilityId}/patient/{patientId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> UpdateAcquisitionLogAsync(
        long id,
        object request,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/acquisition-logs/{id}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetFhirQueriesAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/FhirQueries")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> GetAuthenticationConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration/authentication")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CreateAuthenticationConfigurationAsync(
        string facilityId,
        object request,
        CancellationToken cancellationToken = default) =>
        // The body carries passwords, client secrets, keys, or custom auth headers, so it must not be copied into LinkApiResponse.RequestBody
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration/authentication")
            .PostJsonAsync(request, cancellationToken: cancellationToken),
            captureRequestBody: false);

    public Task<LinkApiResponse> UpdateAuthenticationConfigurationAsync(
        string facilityId,
        object request,
        CancellationToken cancellationToken = default) =>
        // The body carries passwords, client secrets, keys, or custom auth headers, so it must not be copied into LinkApiResponse.RequestBody
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration/authentication")
            .PutJsonAsync(request, cancellationToken: cancellationToken),
            captureRequestBody: false);

    public Task<LinkApiResponse> DeleteAuthenticationConfigurationAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"data-acquisition/{facilityId}/fhirQueryConfiguration/authentication")
            .DeleteAsync(cancellationToken: cancellationToken));

    private IFlurlRequest SftpSearch(
        string? facilityId,
        string? status,
        string? acquisitionType,
        string? subType,
        int pageNumber,
        int pageSize,
        string? sortBy,
        string? sortOrder,
        bool? includeDeleted)
    {
        var request = Request("data-acquisition/sftp-logs")
            .SetQueryParam("pageNumber", pageNumber)
            .SetQueryParam("pageSize", pageSize);
        request = Text(request, "facilityId", facilityId);
        request = Text(request, "status", status);
        request = Text(request, "acquisitionType", acquisitionType);
        request = Text(request, "subType", subType);
        request = Text(request, "sortBy", sortBy);
        request = Text(request, "sortOrder", sortOrder);
        if (includeDeleted.HasValue)
            request = request.SetQueryParam("includeDeleted", includeDeleted.Value);
        return request;
    }

    private static IFlurlRequest Text(IFlurlRequest request, string name, string? value) =>
        string.IsNullOrWhiteSpace(value) ? request : request.SetQueryParam(name, value);

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    /// <summary>
    /// Reads the browser antiforgery token: <c>GET /api/data-acquisition/antiforgery-token</c>.
    /// </summary>
    public async Task<LinkApiResponse<AntiforgeryTokenApiModel>> GetAntiforgeryTokenAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync<AntiforgeryTokenApiModel>(() =>
            Request("data-acquisition/antiforgery-token").GetAsync(cancellationToken: cancellationToken));

        return new LinkApiResponse<AntiforgeryTokenApiModel>
        {
            StatusCode = response.StatusCode,
            Body = response.Body,
            ContentType = response.ContentType,
            RawBody = RedactAntiforgeryToken(response.RawBody),
            RequestUrl = response.RequestUrl,
            RequestMethod = response.RequestMethod,
            RequestBody = response.RequestBody,
            TraceId = response.TraceId
        };
    }

    /// <summary>
    /// Replaces a token property value. A body that cannot be read as JSON is dropped, so a token
    /// that arrived in an unexpected shape is not kept on the response callers display.
    /// </summary>
    private static string? RedactAntiforgeryToken(string? rawBody)
    {
        if (string.IsNullOrEmpty(rawBody))
            return rawBody;

        try
        {
            using var document = JsonDocument.Parse(rawBody);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return OmittedAntiforgeryBody;

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    if (property.Name.Equals("token", StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == JsonValueKind.String)
                    {
                        writer.WriteString(property.Name, "[redacted]");
                    }
                    else
                    {
                        property.WriteTo(writer);
                    }
                }

                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
        catch (JsonException)
        {
            return OmittedAntiforgeryBody;
        }
    }

    private const string OmittedAntiforgeryBody =
        "Response body was omitted so the antiforgery token is not stored.";
}

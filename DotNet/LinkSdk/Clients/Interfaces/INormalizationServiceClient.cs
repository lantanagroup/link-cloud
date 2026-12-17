using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Models.Responses;

namespace LantanaGroup.Link.Sdk.Clients;

public interface INormalizationServiceClient
{
    Task<LinkApiResponse<PagedConfigModel<NormalizationOperationApiModel>>> SearchFacilityOperationsAsync(string facilityId, bool includeDisabled = true, int pageSize = 100, int pageNumber = 1, CancellationToken cancellationToken = default, string? resourceType = null, Guid? operationId = null, string? sortBy = null, string? sortOrder = null);
    Task<LinkApiResponse<PagedConfigModel<NormalizationOperationApiModel>>> SearchVendorVersionOperationsAsync(Guid vendorVersionId, bool includeDisabled = true, int pageSize = 100, int pageNumber = 1, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> CreateOperationAsync(CreateNormalizationOperationRequestApiModel requestBody, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> UpdateOperationAsync(UpdateNormalizationOperationRequestApiModel requestBody, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<NormalizationResourceApiModel>>> GetResourcesAsync(CancellationToken cancellationToken = default);
    Task<LinkApiResponse<string>> TestOperationAsync(Guid operationId, string facilityId, string resourceJson, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteFacilityOperationsAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteFacilityOperationAsync(string facilityId, Guid operationId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteVendorVersionOperationsAsync(Guid vendorVersionId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteVendorVersionOperationAsync(Guid vendorVersionId, Guid operationId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<NormalizationOperationSequenceApiModel>>> GetOperationSequencesAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> CreateOperationSequencesAsync(string facilityId, string resourceType, List<CreateNormalizationOperationSequenceApiModel> sequences, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteOperationSequencesAsync(string facilityId, string? resourceType = null, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<NormalizationVendorVersionOperationPresetApiModel>> CreateVendorVersionOperationPresetAsync(CreateNormalizationVendorVersionOperationPresetRequestApiModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<NormalizationVendorVersionOperationPresetApiModel>>> GetVendorVersionOperationPresetsAsync(Guid? vendorVersionId = null, string? resource = null, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteVendorVersionOperationPresetAsync(Guid vendorVersionId, Guid presetId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<PagedConfigModel<FacilityLocationTreeApiModel>>> GetFacilityLocationsAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityLocationApiModel>> GetFacilityLocationAsync(string facilityId, string locationId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityLocationApiModel>> CreateFacilityLocationAsync(string facilityId, CreateFacilityLocationRequestApiModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<PagedConfigModel<FacilityLocationLocalCodeMappingApiModel>>> SearchFacilityLocationLocalCodeMappingsAsync(SearchFacilityLocationLocalCodeMappingsRequestApiModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityLocationLocalCodeMappingApiModel>> GetFacilityLocationLocalCodeMappingAsync(string mappingId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityLocationLocalCodeMappingApiModel>> CreateFacilityLocationLocalCodeMappingAsync(string facilityId, CreateFacilityLocationLocalCodeMappingRequestApiModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityLocationLocalCodeMappingApiModel>> UpdateFacilityLocationLocalCodeMappingAsync(string mappingId, UpdateFacilityLocationLocalCodeMappingRequestApiModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteFacilityLocationLocalCodeMappingAsync(string mappingId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteFacilityLocationLocalCodeMappingsForFacilityAsync(string facilityId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Searches operations across facilities and vendor versions:
    /// <c>GET /api/normalization/Operations</c>. Facility id is optional.
    /// </summary>
    Task<LinkApiResponse<PagedConfigModel<NormalizationOperationApiModel>>> SearchOperationsAsync(
        string? facilityId = null,
        string? operationType = null,
        string? resourceType = null,
        Guid? operationId = null,
        bool includeDisabled = false,
        Guid? vendorVersionId = null,
        string? sortBy = null,
        string? sortOrder = null,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default);

    Task<LinkApiResponse<NormalizationReportSummaryApiModel>> GetReportSummaryAsync(string reportId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<HslocCodeApiModel>>> GetHslocCodesAsync(bool includeInactive = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// One page of HSLOC codes matching <paramref name="search"/>: <c>GET /api/normalization/HSLOC/search</c>.
    /// Stub: Normalization does not serve this route yet, so it answers 501 without a request.
    /// </summary>
    Task<LinkApiResponse<PagedConfigModel<HslocCodeApiModel>>> SearchHslocCodesAsync(string? search = null, bool includeInactive = false, int pageNumber = 1, int pageSize = 10, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> UpdateHslocCodesAsync(string oldVersion, string newVersion, Stream csvFile, string fileName = "hsloc.csv", CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteHslocCodeAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Deletes every HSLOC code, across all versions: <c>DELETE /api/normalization/HSLOC</c>.</summary>
    Task<LinkApiResponse> DeleteAllHslocCodesAsync(CancellationToken cancellationToken = default);
}

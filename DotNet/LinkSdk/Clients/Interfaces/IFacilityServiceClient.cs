using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Integration.Tenant;
using LantanaGroup.Link.Shared.Application.Models.Tenant;

namespace LantanaGroup.Link.Sdk.Clients;

public interface IFacilityServiceClient
{
    Task<LinkApiResponse<FacilityModel>> CreateAsync(FacilityModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<FacilityModel>> GetAsync(string facilityId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates a facility. Leaving <see cref="FacilityModel.NhsnOrgId"/> unset keeps the facility's NHSN Org ID;
    /// setting it to null or an empty string clears it.
    /// </summary>
    Task<LinkApiResponse<FacilityModel>> UpdateAsync(string facilityId,
                                                     FacilityModel request,
                                                     CancellationToken cancellationToken = default);

    Task<LinkApiResponse<VendorModel>> CreateVendorAsync(CreateVendorModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<VendorModel>> GetVendorAsync(Guid vendorId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<VendorModel>>> GetVendorsAsync(CancellationToken cancellationToken = default);
    Task<LinkApiResponse<VendorModel>> UpdateVendorAsync(Guid vendorId, UpdateVendorModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteVendorAsync(Guid vendorId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<VendorVersionModel>> CreateVendorVersionAsync(CreateVendorVersionModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<VendorVersionModel>> GetVendorVersionAsync(Guid vendorVersionId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<List<VendorVersionModel>>> GetVendorVersionsAsync(Guid? vendorId = null, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<VendorVersionModel>> UpdateVendorVersionAsync(Guid vendorVersionId, UpdateVendorVersionModel request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteVendorVersionAsync(Guid vendorVersionId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> CheckFacilityExistsAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> DeleteAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> SoftDeleteAsync(string facilityId, CancellationToken cancellationToken = default);
    Task<LinkApiResponse> RestoreAsync(string facilityId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Facilities, as the raw response. <paramref name="vendorId"/> limits them to one vendor's; it is
    /// sent as <c>vendor.id</c> and omitted from the query when null.
    /// </summary>
    Task<LinkApiResponse> SearchFacilitiesAsync(string? facilityId = null, int pageSize = 10, int pageNumber = 1, Guid? vendorId = null, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<Dictionary<string, string>>> GetFacilityListAsync(string? search = null, bool includeDeleted = false, CancellationToken cancellationToken = default);

    /// <summary>Facility page rows, including <see cref="FacilitySummary.IsTest"/>.</summary>
    Task<LinkApiResponse<List<FacilitySummary>>> GetFacilitySummariesAsync(string? search = null, bool includeDeleted = false, CancellationToken cancellationToken = default);

    /// <summary>Test flag, deleted flag, NHSN org id, and name for the facility ids on one page.</summary>
    Task<LinkApiResponse<List<FacilityFlag>>> GetFacilityFlagsAsync(FacilityFlagRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Paged facilities. <paramref name="isTest"/> limits the page to test or real facilities.
    /// <paramref name="search"/> is sent as <c>facilityName</c>. Tenant matches that term against
    /// the name, the facility id, and the NHSN org id. <paramref name="includeDeleted"/> defaults
    /// to false and is omitted from the query unless it is true. <paramref name="vendorId"/> limits
    /// the page to one vendor's facilities; it is sent as <c>vendor.id</c> and omitted when null.
    /// </summary>
    Task<LinkApiResponse<PagedConfigModel<FacilityModel>>> SearchFacilitiesPageAsync(
        bool? isTest = null,
        string? sortBy = null,
        string? sortOrder = null,
        int pageSize = 10,
        int pageNumber = 1,
        string? search = null,
        bool includeDeleted = false,
        Guid? vendorId = null,
        CancellationToken cancellationToken = default);

    /// <summary>Facility totals, and how many of an optional id set exist: <c>POST /api/Facility/counts</c>.</summary>
    Task<LinkApiResponse<FacilityCounts>> GetFacilityCountsAsync(FacilityCountRequest request, CancellationToken cancellationToken = default);
    Task<LinkApiResponse<GenerateAdhocReportResponseApiModel>> GenerateAdhocReportAsync(string facilityId, AdHocReportRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reruns a report from its cached data. Answers 409, with the reason on the Problem Details, when the
    /// report's clinical data is pending deletion or has been removed by a retention cleanup.
    /// </summary>
    Task<LinkApiResponse<GenerateAdhocReportResponseApiModel>> RegenerateReportAsync(string facilityId, RegenerateReportRequest request, CancellationToken cancellationToken = default);
}

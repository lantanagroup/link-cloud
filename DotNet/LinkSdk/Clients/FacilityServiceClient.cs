using Flurl.Http;
using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Shared.Application.Extensions.Security;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Integration.Tenant;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Sdk.Clients;

public class FacilityServiceClient : LinkApiClientBase, IFacilityServiceClient
{
    /// <summary>
    /// The query parameter Tenant's <c>GET /api/Facility</c> reads the vendor filter from. The dotted
    /// name is the one the Admin UI sends; the controller binds it by that exact name.
    /// </summary>
    private const string VendorIdQueryParameter = "vendor.id";

    private readonly IOptions<ServiceRegistry> _serviceRegistry;

    public FacilityServiceClient(
        IOptions<ServiceRegistry> serviceRegistry,
        IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> bearerOptions,
        IOptions<LinkTokenServiceSettings> tokenServiceSettings,
        ICreateSystemToken tokenService)
        : base(
            serviceRegistry.Value.TenantServiceApiUrl
                ?? throw new InvalidOperationException("Tenant service URL is not configured in ServiceRegistry."),
            bearerOptions, tokenServiceSettings, tokenService)
    {
        _serviceRegistry = serviceRegistry;
    }

    /// <summary>Sends this client's calls through Admin.BFF with the same relative paths.</summary>
    public FacilityServiceClient(
        AdminBffRoute route,
        IOptions<ServiceRegistry> serviceRegistry,
        IOptions<BackendAuthenticationServiceExtension.LinkBearerServiceOptions> bearerOptions,
        IOptions<LinkTokenServiceSettings> tokenServiceSettings,
        ICreateSystemToken tokenService)
        : base(route, bearerOptions, tokenServiceSettings, tokenService)
    {
        _serviceRegistry = serviceRegistry;
    }

    public Task<LinkApiResponse<FacilityModel>> CreateAsync(
        FacilityModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FacilityModel>(() => Request("/Facility")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<FacilityModel>> GetAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync<FacilityModel>(() => Request($"/Facility/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<FacilityModel>> UpdateAsync(
        string facilityId,
        FacilityModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FacilityModel>(() => Request($"/Facility/{facilityId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<VendorModel>> CreateVendorAsync(
        CreateVendorModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorModel>(() => Request("/Vendor")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<VendorModel>> GetVendorAsync(
        Guid vendorId,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorModel>(() => Request($"/Vendor/{vendorId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<VendorModel>>> GetVendorsAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync<List<VendorModel>>(() => Request("/Vendor")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<VendorModel>> UpdateVendorAsync(
        Guid vendorId,
        UpdateVendorModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorModel>(() => Request($"/Vendor/{vendorId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteVendorAsync(
        Guid vendorId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"/Vendor/{vendorId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<VendorVersionModel>> CreateVendorVersionAsync(
        CreateVendorVersionModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorVersionModel>(() => Request("/VendorVersion")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<VendorVersionModel>> GetVendorVersionAsync(
        Guid vendorVersionId,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorVersionModel>(() => Request($"/VendorVersion/{vendorVersionId}")
            .GetAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse<List<VendorVersionModel>>> GetVendorVersionsAsync(
        Guid? vendorId = null,
        CancellationToken cancellationToken = default)
    {
        var request = Request("/VendorVersion");
        if (vendorId.HasValue)
            request = request.SetQueryParam("vendorId", vendorId.Value);

        return SendAsync<List<VendorVersionModel>>(() => request
            .GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse<VendorVersionModel>> UpdateVendorVersionAsync(
        Guid vendorVersionId,
        UpdateVendorVersionModel request,
        CancellationToken cancellationToken = default) =>
        SendAsync<VendorVersionModel>(() => Request($"/VendorVersion/{vendorVersionId}")
            .PutJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse> DeleteVendorVersionAsync(
        Guid vendorVersionId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"/VendorVersion/{vendorVersionId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> CheckFacilityExistsAsync(
        string facilityId,
        CancellationToken cancellationToken = default)
    {
        if (_serviceRegistry.Value.TenantService?.CheckIfTenantExists != true)
            return Task.FromResult(new LinkApiResponse { StatusCode = 200 });

        return SendAsync(() => Request($"/Facility/{facilityId}")
            .GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse> DeleteAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"/Facility/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SoftDeleteAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"/Facility/softDelete/{facilityId}")
            .DeleteAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> RestoreAsync(
        string facilityId,
        CancellationToken cancellationToken = default) =>
        SendAsync(() => Request($"/Facility/restore/{facilityId}")
            .PatchAsync(cancellationToken: cancellationToken));

    public Task<LinkApiResponse> SearchFacilitiesAsync(
        string? facilityId = null,
        int pageSize = 10,
        int pageNumber = 1,
        Guid? vendorId = null,
        CancellationToken cancellationToken = default)
    {
        var req = Request("/Facility")
            .SetQueryParam("pageSize", pageSize)
            .SetQueryParam("pageNumber", pageNumber);
        if (!string.IsNullOrWhiteSpace(facilityId))
            req = req.SetQueryParam("facilityId", facilityId);
        if (vendorId is Guid vendor)
            req = req.SetQueryParam(VendorIdQueryParameter, vendor);
        return SendAsync(() => req.GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse<Dictionary<string, string>>> GetFacilityListAsync(
        string? search = null,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        var req = Request("/Facility/list")
            .SetQueryParam("includeDeleted", includeDeleted);
        if (!string.IsNullOrWhiteSpace(search))
            req = req.SetQueryParam("search", search);
        return SendAsync<Dictionary<string, string>>(() => req.GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse<List<FacilitySummary>>> GetFacilitySummariesAsync(
        string? search = null,
        bool includeDeleted = false,
        CancellationToken cancellationToken = default)
    {
        var req = Request("/Facility/summaries")
            .SetQueryParam("includeDeleted", includeDeleted);
        if (!string.IsNullOrWhiteSpace(search))
            req = req.SetQueryParam("search", search);
        return SendAsync<List<FacilitySummary>>(() => req.GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse<List<FacilityFlag>>> GetFacilityFlagsAsync(
        FacilityFlagRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<List<FacilityFlag>>(() => Request("/Facility/flags")
            .PostJsonAsync(request ?? new FacilityFlagRequest(), cancellationToken: cancellationToken));

    public Task<LinkApiResponse<PagedConfigModel<FacilityModel>>> SearchFacilitiesPageAsync(
        bool? isTest = null,
        string? sortBy = null,
        string? sortOrder = null,
        int pageSize = 10,
        int pageNumber = 1,
        string? search = null,
        bool includeDeleted = false,
        Guid? vendorId = null,
        CancellationToken cancellationToken = default)
    {
        var req = Request("/Facility")
            .SetQueryParam("pageSize", pageSize)
            .SetQueryParam("pageNumber", pageNumber);
        if (isTest is bool test)
            req = req.SetQueryParam("isTest", test);
        if (!string.IsNullOrWhiteSpace(sortBy))
            req = req.SetQueryParam("sortBy", sortBy);
        if (!string.IsNullOrWhiteSpace(sortOrder))
            req = req.SetQueryParam("sortOrder", sortOrder);
        if (!string.IsNullOrWhiteSpace(search))
            req = req.SetQueryParam("facilityName", search.Trim());
        if (includeDeleted)
            req = req.SetQueryParam("includeDeleted", true);
        if (vendorId is Guid vendor)
            req = req.SetQueryParam(VendorIdQueryParameter, vendor);
        return SendAsync<PagedConfigModel<FacilityModel>>(() => req.GetAsync(cancellationToken: cancellationToken));
    }

    public Task<LinkApiResponse<FacilityCounts>> GetFacilityCountsAsync(
        FacilityCountRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<FacilityCounts>(() => Request("/Facility/counts")
            .PostJsonAsync(request ?? new FacilityCountRequest(), cancellationToken: cancellationToken));

    public Task<LinkApiResponse<GenerateAdhocReportResponseApiModel>> GenerateAdhocReportAsync(
        string facilityId,
        AdHocReportRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<GenerateAdhocReportResponseApiModel>(() => Request($"/Facility/{facilityId}/AdHocReport")
            .PostJsonAsync(request, cancellationToken: cancellationToken));

    public Task<LinkApiResponse<GenerateAdhocReportResponseApiModel>> RegenerateReportAsync(
        string facilityId,
        RegenerateReportRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<GenerateAdhocReportResponseApiModel>(() => Request($"/Facility/{facilityId}/RegenerateReport")
            .PostJsonAsync(request, cancellationToken: cancellationToken));
}

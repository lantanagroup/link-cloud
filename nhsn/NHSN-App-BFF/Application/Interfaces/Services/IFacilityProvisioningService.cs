using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// Seeds what a facility needs before it can generate a test report: its measure enrollment in DMRP
/// and its DataAcquisition query plan. Call it only after the facility exists in Tenant. Never
/// throws: a downstream failure is logged and the caller's save carries on.
/// </summary>
public interface IFacilityProvisioningService
{
    Task ProvisionAsync(string facilityId, EhrVendor? vendor, CancellationToken cancellationToken = default);
}

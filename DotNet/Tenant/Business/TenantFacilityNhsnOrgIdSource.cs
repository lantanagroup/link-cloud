using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.Shared.Domain.Repositories.Interfaces;
using LantanaGroup.Link.Tenant.Entities;

namespace LantanaGroup.Link.Tenant.Business;

/// <summary>
/// Supplies the DMRP module with a facility's NHSN org id from Tenant's own facility table.
/// </summary>
public sealed class TenantFacilityNhsnOrgIdSource : IFacilityNhsnOrgIdSource
{
    private readonly IEntityRepository<Facility> _facilities;

    public TenantFacilityNhsnOrgIdSource(IEntityRepository<Facility> facilities)
    {
        _facilities = facilities ?? throw new ArgumentNullException(nameof(facilities));
    }

    /// <summary>
    /// Returns the org id of the facility with this facility id, or null when it has none or there is
    /// no such facility.
    /// </summary>
    public async Task<string?> GetNhsnOrgIdAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        var facility = await _facilities.FirstOrDefaultAsync(f => f.FacilityId == facilityId, cancellationToken);

        return facility?.NhsnOrgId;
    }
}

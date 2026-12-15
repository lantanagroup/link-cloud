namespace LantanaGroup.Link.DMRP.Business;

/// <summary>
/// The module's default <see cref="IFacilityNhsnOrgIdSource"/> for a host that registers none: no
/// facility has an org id, so DMRP is queried by the facility id, as before the org id existed.
/// </summary>
public sealed class NoFacilityNhsnOrgIds : IFacilityNhsnOrgIdSource
{
    /// <summary>
    /// Always null.
    /// </summary>
    public Task<string?> GetNhsnOrgIdAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<string?>(null);
    }
}

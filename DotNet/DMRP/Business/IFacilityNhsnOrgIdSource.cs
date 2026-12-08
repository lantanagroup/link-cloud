namespace LantanaGroup.Link.DMRP.Business;

/// <summary>
/// Answers a facility's NHSN org id, which the DMRP API is queried by. Facilities live in the host's
/// own tables, so the host supplies this; the module registers a default that knows none.
/// </summary>
public interface IFacilityNhsnOrgIdSource
{
    /// <summary>
    /// Returns the facility's NHSN org id, or null when it has none set or the facility is unknown.
    /// </summary>
    Task<string?> GetNhsnOrgIdAsync(string facilityId, CancellationToken cancellationToken = default);
}

namespace LantanaGroup.Link.Shared.Application.Utilities;

/// <summary>
/// Decides which value stands for a facility wherever NHSN expects its organization id.
/// </summary>
public static class NhsnOrgIdResolver
{
    /// <summary>
    /// Returns the facility's NHSN org id when it is set, otherwise the facility id. Facilities created
    /// before the org id field existed have it empty, and their facility id is what they submitted under.
    /// </summary>
    /// <param name="nhsnOrgId">The facility's NHSN org id, or null or blank when not set.</param>
    /// <param name="facilityId">The facility's Tenant facility id.</param>
    /// <returns>The value to use as the NHSN org id.</returns>
    public static string Resolve(string? nhsnOrgId, string facilityId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(facilityId);

        if (string.IsNullOrWhiteSpace(nhsnOrgId))
        {
            return facilityId;
        }

        return nhsnOrgId.Trim();
    }
}

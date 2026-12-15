using System.Text.RegularExpressions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

/// <summary>
/// Reads the NHSN org id out of the token's facility claim, which NHSN issues as the facility's org id.
/// </summary>
public static partial class NhsnOrgIdClaim
{
    /// <summary>
    /// Returns the claim when it is a 5-digit NHSN org id, otherwise null. Tenant rejects any other
    /// value, so a claim in another shape (a test or local token) leaves the facility's org id unset
    /// rather than failing the onboarding save.
    /// </summary>
    public static string? ToNhsnOrgId(string? facilityClaim)
    {
        if (facilityClaim is null || !FiveDigits().IsMatch(facilityClaim))
        {
            return null;
        }

        return facilityClaim;
    }

    // [0-9] rather than \d, which also matches non-ASCII digits.
    [GeneratedRegex("^[0-9]{5}$")]
    private static partial Regex FiveDigits();
}

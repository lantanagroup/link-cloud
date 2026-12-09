namespace Link.UI.Services;

/// <summary>
/// How a facility is named on a list that already has the facility id.
/// An NHSN org id replaces the id. The facility id stays the link target.
/// </summary>
public static class FacilityLabelRules
{
    public const int OrgSearchPageSize = 25;
    public const int OrgPickLimit = 5;

    public static string Text(string? facilityId, string? nhsnOrgId, string? facilityName)
    {
        var id = facilityId?.Trim() ?? "";
        var org = nhsnOrgId?.Trim();
        if (string.IsNullOrEmpty(org))
            return id;

        var name = facilityName?.Trim();
        return string.IsNullOrEmpty(name) ? org : org + " / " + name;
    }

    /// <summary>A stored NHSN org id is exactly five digits.</summary>
    public static bool LooksLikeOrgId(string? value)
    {
        var term = value?.Trim();
        if (term is not { Length: 5 })
            return false;

        foreach (var character in term)
        {
            if (!char.IsDigit(character))
                return false;
        }

        return true;
    }
}

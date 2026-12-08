namespace Link.UI.Services;

/// <summary>
/// The tenant list asks Tenant for one page. Sort, search, and the deleted filter stay on that call.
/// </summary>
public static class TenantListRules
{
    public const int DefaultPageSize = 25;
    public static readonly int[] PageSizes = [25, 50, 100];
    public const string DefaultSort = "FacilityName";
    public const string Ascending = "Ascending";
    public const string Descending = "Descending";

    public static readonly string[] SortColumns = ["FacilityName", "FacilityId", "NhsnOrgId", "IsDeleted"];

    public static int ClampPageSize(int pageSize) =>
        PageSizes.Contains(pageSize) ? pageSize : DefaultPageSize;

    public static int ClampPage(int page) => page < 1 ? 1 : page;

    /// <summary>
    /// Real facilities are not test facilities. Automation facilities are. All, and a shell with
    /// automation turned off, do not send the filter.
    /// </summary>
    public static bool? IsTestFilter(bool automationOn, string? scope)
    {
        if (!automationOn)
            return null;

        var normalized = AutomationMarkRules.NormalizeScope(scope);
        if (normalized == AutomationMarkRules.Automation)
            return true;
        if (normalized == AutomationMarkRules.Real)
            return false;
        return null;
    }

    public static string NormalizeSort(string? sortBy)
    {
        foreach (var column in SortColumns)
        {
            if (string.Equals(column, sortBy?.Trim(), StringComparison.OrdinalIgnoreCase))
                return column;
        }

        return DefaultSort;
    }

    public static string NormalizeOrder(string? sortOrder) =>
        string.Equals(sortOrder?.Trim(), Descending, StringComparison.OrdinalIgnoreCase)
            ? Descending
            : Ascending;

    public static string NextOrder(string? currentSort, string? currentOrder, string column) =>
        string.Equals(NormalizeSort(currentSort), column, StringComparison.OrdinalIgnoreCase)
        && string.Equals(NormalizeOrder(currentOrder), Ascending, StringComparison.Ordinal)
            ? Descending
            : Ascending;

    public static Dictionary<string, string> Route(
        string? search,
        bool includeDeleted,
        string? scopeQuery,
        string sortBy,
        string sortOrder,
        int page,
        int pageSize)
    {
        var route = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["pageSize"] = ClampPageSize(pageSize).ToString(),
            ["sortBy"] = NormalizeSort(sortBy),
            ["sortOrder"] = NormalizeOrder(sortOrder)
        };
        if (!string.IsNullOrWhiteSpace(search))
            route["search"] = search;
        if (includeDeleted)
            route["includeDeleted"] = "true";
        if (!string.IsNullOrWhiteSpace(scopeQuery))
            route["scope"] = scopeQuery;
        if (page > 1)
            route["page"] = page.ToString();
        return route;
    }
}

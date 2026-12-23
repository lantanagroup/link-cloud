using LantanaGroup.Link.Sdk.ApiClient;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Tenant;

namespace Link.UI.Services;

/// <summary>
/// Which facilities are test facilities, read from Tenant with the facility page.
/// One call covers the ids on a page. A miss is not "none of these are test facilities".
/// </summary>
public sealed class FacilityTestLookup
{
    private readonly IFacilityServiceClient _facilities;
    private readonly ILogger<FacilityTestLookup> _logger;

    public FacilityTestLookup(IFacilityServiceClient facilities, ILogger<FacilityTestLookup> logger)
    {
        _facilities = facilities;
        _logger = logger;
    }

    public async Task<FacilityTestRead> ReadAsync(string? facilityId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return FacilityTestRead.Known(false);

        try
        {
            var response = await _facilities.GetAsync(facilityId.Trim(), cancellationToken);
            if (response.StatusCode == StatusCodes.Status404NotFound)
                return FacilityTestRead.Known(false);
            if (!response.IsSuccessStatusCode || response.Body is null)
                return FacilityTestRead.Miss;
            return FacilityTestRead.Known(response.Body.IsTest == true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Facility test flag could not be read.");
            return FacilityTestRead.Miss;
        }
    }

    public async Task<FacilityTestIndex> ForIdsAsync(IEnumerable<string?> facilityIds, CancellationToken cancellationToken)
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in facilityIds)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            var id = raw.Trim();
            if (seen.Add(id))
                ids.Add(id);
        }

        if (ids.Count == 0)
            return FacilityTestIndex.None;

        try
        {
            var response = await _facilities.GetFacilityFlagsAsync(new FacilityFlagRequest { FacilityIds = ids }, cancellationToken);
            if (!response.IsSuccessStatusCode || response.Body is null)
                return FacilityTestIndex.Unreachable;
            return FacilityTestIndex.FromFlags(response.Body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Facility test flags could not be read.");
            return FacilityTestIndex.Unreachable;
        }
    }

    public async Task<FacilityTestIndex> NewestTestFacilitiesAsync(int max, CancellationToken cancellationToken)
    {
        var take = max < 1 ? 1 : max;
        try
        {
            var response = await _facilities.SearchFacilitiesPageAsync(
                isTest: true,
                sortBy: "CreateDate",
                sortOrder: "Descending",
                pageSize: take,
                pageNumber: 1,
                cancellationToken: cancellationToken);
            if (response.StatusCode == StatusCodes.Status204NoContent)
                return FacilityTestIndex.None;
            if (!response.IsSuccessStatusCode || response.Body is null)
                return FacilityTestIndex.Unreachable;

            var ids = response.Body.Records
                .Select(facility => facility.FacilityId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!.Trim())
                .ToList();
            var total = response.Body.Metadata?.TotalCount ?? ids.Count;
            return FacilityTestIndex.FromIds(ids, truncated: total > ids.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Test facilities could not be listed.");
            return FacilityTestIndex.Unreachable;
        }
    }

    /// <summary>
    /// One paged Tenant search for a five-digit value. Deleted facilities stay in the page,
    /// because their report schedules still exist. The page is bounded. An exact facility id
    /// on that page wins. Otherwise one exact org id wins.
    /// </summary>
    public async Task<FacilityOrgResolution> ResolveOrgIdAsync(string? value, CancellationToken cancellationToken)
    {
        var term = value?.Trim() ?? "";
        try
        {
            var response = await _facilities.SearchFacilitiesPageAsync(
                search: term,
                pageSize: FacilityLabelRules.OrgSearchPageSize,
                pageNumber: 1,
                includeDeleted: true,
                cancellationToken: cancellationToken);
            if (response.StatusCode == StatusCodes.Status204NoContent
                || (response.IsSuccessStatusCode && (response.Body is null || response.Body.Records.Count == 0)))
            {
                return FacilityOrgResolution.None(term);
            }

            if (!response.IsSuccessStatusCode || response.Body is null)
                return FacilityOrgResolution.Unreachable();

            return FacilityOrgResolution.FromPage(term, response.Body.Records);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Facility org id search could not be read.");
            return FacilityOrgResolution.Unreachable();
        }
    }

    /// <summary>
    /// Chooses the facility set for a Reports or Logs page.
    /// With automation disabled the page is the caller's normal query and nothing is dropped.
    /// </summary>
    public async Task<FacilityPageScope> ResolvePageAsync(
        bool automationEnabled,
        string? scope,
        string? facilityId,
        CancellationToken cancellationToken)
    {
        if (!automationEnabled)
            return new FacilityPageScope { UseNamedFacility = true };

        var facility = string.IsNullOrWhiteSpace(facilityId) ? null : facilityId.Trim();
        if (AutomationMarkRules.IsAutomation(scope))
        {
            if (facility is not null)
            {
                var read = await ReadAsync(facility, cancellationToken);
                if (!read.Reachable)
                    return new FacilityPageScope { EmptyNote = AutomationMarkRules.OwnershipUnreachable };
                if (!read.IsTest)
                    return new FacilityPageScope { EmptyNote = AutomationMarkRules.NotOwnedNote };
                return new FacilityPageScope { UseNamedFacility = true, KnownTest = true };
            }

            var newest = await NewestTestFacilitiesAsync(AutomationMarkRules.MaxFacilitySearches, cancellationToken);
            if (!newest.Reachable)
                return new FacilityPageScope { EmptyNote = AutomationMarkRules.OwnershipUnreachable };
            return new FacilityPageScope
            {
                FacilityIds = newest.Ids,
                Truncated = newest.Truncated,
                KnownTest = true
            };
        }

        if (facility is not null && AutomationMarkRules.IsReal(scope))
        {
            var read = await ReadAsync(facility, cancellationToken);
            if (!read.Reachable)
                return new FacilityPageScope { EmptyNote = AutomationMarkRules.OwnershipUnreachable };
            if (read.IsTest)
                return new FacilityPageScope { EmptyNote = AutomationMarkRules.OwnedFacilityNote };
            return new FacilityPageScope { UseNamedFacility = true };
        }

        return new FacilityPageScope
        {
            UseNamedFacility = true,
            DropTestRows = AutomationMarkRules.IsReal(scope)
        };
    }
}

public readonly record struct FacilityTestRead(bool Reachable, bool IsTest)
{
    public static FacilityTestRead Miss { get; } = new(false, false);

    public static FacilityTestRead Known(bool isTest) => new(true, isTest);
}

/// <summary>
/// The test facilities in one Tenant answer. <see cref="Reachable"/> false means the answer is missing.
/// </summary>
public sealed class FacilityTestIndex
{
    public static FacilityTestIndex None { get; } = new(true, [], false);

    public static FacilityTestIndex Unreachable { get; } = new(false, [], false);

    private readonly HashSet<string> _testIds;
    private readonly HashSet<string>? _knownIds;
    private readonly Dictionary<string, FacilityFlag> _rows;

    private FacilityTestIndex(
        bool reachable,
        IReadOnlyList<string> ids,
        bool truncated,
        IEnumerable<string>? knownIds = null,
        IReadOnlyDictionary<string, FacilityFlag>? rows = null)
    {
        Reachable = reachable;
        Ids = ids;
        Truncated = truncated;
        _testIds = new HashSet<string>(ids, StringComparer.OrdinalIgnoreCase);
        _knownIds = knownIds is null ? null : new HashSet<string>(knownIds, StringComparer.OrdinalIgnoreCase);
        _rows = rows is null
            ? new Dictionary<string, FacilityFlag>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, FacilityFlag>(rows, StringComparer.OrdinalIgnoreCase);
    }

    public bool Reachable { get; }

    public bool Truncated { get; }

    public IReadOnlyList<string> Ids { get; }

    public bool IsTest(string? facilityId) =>
        !string.IsNullOrWhiteSpace(facilityId) && _testIds.Contains(facilityId.Trim());

    /// <summary>
    /// True when Tenant answered a flag read and did not list this facility, for example after an
    /// automation run removed its facility. Such a row cannot be resubmitted.
    /// </summary>
    public bool IsMissing(string? facilityId) =>
        _knownIds is not null && !string.IsNullOrWhiteSpace(facilityId) && !_knownIds.Contains(facilityId.Trim());

    /// <summary>
    /// True when Tenant answered a flag read and marked this facility soft-deleted. Its reports are deleted
    /// with it, but one restored on its own is not, and Tenant refuses a rerun for it.
    /// </summary>
    public bool IsDeleted(string? facilityId) =>
        !string.IsNullOrWhiteSpace(facilityId) && _rows.TryGetValue(facilityId.Trim(), out var flag) && flag.IsDeleted;

    /// <summary>
    /// Org id and name when Tenant returned them. The facility id when the lookup missed or the org id is empty.
    /// </summary>
    public string Label(string? facilityId)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return "";

        var id = facilityId.Trim();
        if (!Reachable || !_rows.TryGetValue(id, out var flag))
            return id;

        return FacilityLabelRules.Text(id, flag.NhsnOrgId, flag.FacilityName);
    }

    public static FacilityTestIndex FromFlags(IEnumerable<FacilityFlag> flags)
    {
        var rows = new Dictionary<string, FacilityFlag>(StringComparer.OrdinalIgnoreCase);
        foreach (var flag in flags)
        {
            if (string.IsNullOrWhiteSpace(flag.FacilityId))
                continue;
            rows.TryAdd(flag.FacilityId.Trim(), flag);
        }

        var ids = rows.Values
            .Where(flag => flag.IsTest)
            .Select(flag => flag.FacilityId.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new FacilityTestIndex(true, ids, false, rows.Keys, rows);
    }

    public static FacilityTestIndex FromIds(IReadOnlyList<string> ids, bool truncated) =>
        new(true, ids, truncated);
}

/// <summary>
/// How one list page should load once the caller knows whether automation chrome is on.
/// The flag read is one Tenant call, not one call per row.
/// </summary>
public sealed class FacilityPageScope
{
    public bool UseNamedFacility { get; init; }

    /// <summary>Every row on this page belongs to a test facility. The caller does not need a second read to badge them.</summary>
    public bool KnownTest { get; init; }

    public bool DropTestRows { get; init; }

    public IReadOnlyList<string> FacilityIds { get; init; } = [];

    public bool Truncated { get; init; }

    public string? EmptyNote { get; init; }
}

/// <summary>
/// Result of one bounded facility search for a five-digit NHSN org id.
/// <see cref="Matched"/> means <see cref="FacilityId"/> is the id to pass to Report.
/// </summary>
public sealed class FacilityOrgResolution
{
    public bool Reachable { get; init; }

    public string? FacilityId { get; init; }

    public string? Note { get; init; }

    public bool Matched => Reachable && !string.IsNullOrWhiteSpace(FacilityId) && string.IsNullOrWhiteSpace(Note);

    public static FacilityOrgResolution Unreachable() => new()
    {
        Reachable = false,
        Note = "The facility list could not be reached, so this NHSN Org ID was not resolved."
    };

    public static FacilityOrgResolution None(string term) => new()
    {
        Reachable = true,
        Note = $"No facility has NHSN Org ID {term}."
    };

    public static FacilityOrgResolution FromPage(string term, IReadOnlyList<FacilityModel> records)
    {
        var rows = records.Where(row => !string.IsNullOrWhiteSpace(row.FacilityId)).ToList();
        var exactId = rows.FirstOrDefault(row => string.Equals(row.FacilityId!.Trim(), term, StringComparison.OrdinalIgnoreCase));
        if (exactId is not null)
            return new FacilityOrgResolution { Reachable = true, FacilityId = exactId.FacilityId!.Trim() };

        var exactOrg = rows
            .Where(row => string.Equals(row.NhsnOrgId?.Trim(), term, StringComparison.Ordinal))
            .ToList();
        if (exactOrg.Count == 1)
            return new FacilityOrgResolution { Reachable = true, FacilityId = exactOrg[0].FacilityId!.Trim() };

        if (rows.Count == 1)
            return new FacilityOrgResolution { Reachable = true, FacilityId = rows[0].FacilityId!.Trim() };

        if (rows.Count == 0)
            return None(term);

        var candidates = exactOrg.Count > 1 ? exactOrg : rows;
        var ids = candidates
            .Select(row => row.FacilityId!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(FacilityLabelRules.OrgPickLimit)
            .ToList();
        var listed = string.Join(", ", ids);
        var more = candidates.Count > ids.Count ? " More facilities matched than are listed." : "";
        return new FacilityOrgResolution
        {
            Reachable = true,
            Note = $"Several facilities match NHSN Org ID {term}. Enter one of these facility ids: {listed}.{more}"
        };
    }
}

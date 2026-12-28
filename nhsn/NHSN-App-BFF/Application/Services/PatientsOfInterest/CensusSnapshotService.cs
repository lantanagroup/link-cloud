using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Caching.Memory;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;

// The census pull's read of a facility's six Epic patient lists. Data Acquisition reads each list from
// the EHR in full whatever page is asked for, so the pull reads all six once and keeps them in memory
// for a short time: the results table pages, filters and sorts that snapshot instead of reading the EHR
// on every click. The snapshot holds patient names, so it is never logged and expires on its own.
// Data Acquisition fails the whole read when one list cannot be read, so a failed pull has no counts
// and names only the list that failed.
public sealed class CensusSnapshotService : ICensusSnapshotService
{
    private readonly IPatientListGateway _patientListGateway;
    private readonly IMemoryCache _cache;
    private readonly ILogger<CensusSnapshotService> _logger;

    public CensusSnapshotService(IPatientListGateway patientListGateway, IMemoryCache cache, ILogger<CensusSnapshotService> logger)
    {
        _patientListGateway = patientListGateway;
        _cache = cache;
        _logger = logger;
    }

    public async Task<CensusPullOutcome> PullAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<CensusListResult> lists;
        try
        {
            lists = await ReadAsync(facilityId, cancellationToken);
        }
        catch (PatientListRetrievalFailedException ex)
        {
            Evict(facilityId);
            _logger.LogWarning("Census pull for facility {FacilityId} could not read list {ListKey}: {Error}",
                facilityId.SanitizeForLog(), (ex.ListKey ?? "<none>").SanitizeForLog(), HtmlInputSanitizer.SanitizeAndRemove(ex.Message));
            return new CensusPullOutcome { AllListsFound = false, FailedListKey = ex.ListKey, Lists = [] };
        }

        return new CensusPullOutcome
        {
            AllListsFound = CensusListKeys.All.All(key => lists.Any(list => list.ListKey == key)),
            Lists = lists
                .Select(list => new CensusListSummary { ListKey = list.ListKey, Found = true, PatientCount = list.PatientCount })
                .ToList()
        };
    }

    public async Task<Paged<CensusPatient>?> GetPageAsync(string facilityId, string listKey, CensusPatientQuery query, CancellationToken cancellationToken = default)
    {
        var list = await FindListAsync(facilityId, listKey, cancellationToken);
        if (list is null)
        {
            return null;
        }

        var matches = list.Patients.Where(patient => Matches(patient, query.Search)).ToList();
        var items = Sort(matches, query)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        return new Paged<CensusPatient> { Items = items, Page = query.Page, PageSize = query.PageSize, TotalCount = matches.Count };
    }

    public Task<CensusListResult?> GetListAsync(string facilityId, string listKey, CancellationToken cancellationToken = default) =>
        FindListAsync(facilityId, listKey, cancellationToken);

    public Task<IReadOnlyList<CensusListResult>> GetListsAsync(string facilityId, CancellationToken cancellationToken = default) =>
        LoadAsync(facilityId, cancellationToken);

    public void Evict(string facilityId) => _cache.Remove(SnapshotKey(facilityId));

    private async Task<CensusListResult?> FindListAsync(string facilityId, string listKey, CancellationToken cancellationToken)
    {
        if (!CensusListKeys.All.Contains(listKey))
        {
            return null;
        }

        var lists = await LoadAsync(facilityId, cancellationToken);
        return lists.FirstOrDefault(list => list.ListKey == listKey);
    }

    private async Task<IReadOnlyList<CensusListResult>> LoadAsync(string facilityId, CancellationToken cancellationToken)
    {
        if (_cache.TryGetValue(SnapshotKey(facilityId), out IReadOnlyList<CensusListResult>? lists) && lists is not null)
        {
            return lists;
        }

        return await ReadAsync(facilityId, cancellationToken);
    }

    private async Task<IReadOnlyList<CensusListResult>> ReadAsync(string facilityId, CancellationToken cancellationToken)
    {
        var lists = await _patientListGateway.QueryAllAsync(facilityId, cancellationToken);
        Store(facilityId, lists);
        return lists;
    }

    private void Store(string facilityId, IReadOnlyList<CensusListResult> lists) =>
        _cache.Set(SnapshotKey(facilityId), lists, TimeSpan.FromMinutes(NhsnAppConstants.Poi.SnapshotLifetimeMinutes));

    private static bool Matches(CensusPatient patient, string? search) =>
        string.IsNullOrWhiteSpace(search)
        || patient.Id.Contains(search, StringComparison.OrdinalIgnoreCase)
        || (patient.Name?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);

    private static IEnumerable<CensusPatient> Sort(IEnumerable<CensusPatient> patients, CensusPatientQuery query)
    {
        Func<CensusPatient, string> key = query.SortBy switch
        {
            CensusPatientSort.LastName => patient => patient.LastName ?? patient.Name ?? string.Empty,
            CensusPatientSort.FirstName => patient => patient.FirstName ?? string.Empty,
            _ => patient => patient.Id
        };

        var ordered = query.Descending
            ? patients.OrderByDescending(key, StringComparer.OrdinalIgnoreCase)
            : patients.OrderBy(key, StringComparer.OrdinalIgnoreCase);

        return ordered.ThenBy(patient => patient.Id, StringComparer.OrdinalIgnoreCase);
    }

    private static string SnapshotKey(string facilityId) => $"{NhsnAppConstants.Poi.SnapshotCacheKeyPrefix}:{facilityId}";
}

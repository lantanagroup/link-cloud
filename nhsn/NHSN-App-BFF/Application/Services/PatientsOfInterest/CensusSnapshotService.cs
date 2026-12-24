using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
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
            lists = await _patientListGateway.QueryAllAsync(facilityId, cancellationToken);
        }
        catch (PatientListRetrievalFailedException ex)
        {
            Evict(facilityId);
            _logger.LogWarning("Census pull for facility {FacilityId} could not read list {ListKey}: {Error}",
                facilityId.SanitizeForLog(), (ex.ListKey ?? "<none>").SanitizeForLog(), HtmlInputSanitizer.SanitizeAndRemove(ex.Message));
            return new CensusPullOutcome { AllListsFound = false, FailedListKey = ex.ListKey, Lists = [] };
        }

        _cache.Set(SnapshotKey(facilityId), lists, TimeSpan.FromMinutes(NhsnAppConstants.Poi.SnapshotLifetimeMinutes));

        return new CensusPullOutcome
        {
            AllListsFound = CensusListKeys.All.All(key => lists.Any(list => list.ListKey == key)),
            Lists = lists
                .Select(list => new CensusListSummary { ListKey = list.ListKey, Found = true, PatientCount = list.PatientCount })
                .ToList()
        };
    }

    public void Evict(string facilityId) => _cache.Remove(SnapshotKey(facilityId));

    private static string SnapshotKey(string facilityId) => $"{NhsnAppConstants.Poi.SnapshotCacheKeyPrefix}:{facilityId}";
}

using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Epic. The census pull's read of a facility's six patient lists, kept briefly so the results table can
// page, filter and sort it without another EHR read per click.
public interface ICensusSnapshotService
{
    // Reads all six lists in one call and keeps them. When a list cannot be read, drops any earlier
    // snapshot and returns the failed list's key with no counts.
    Task<CensusPullOutcome> PullAsync(string facilityId, CancellationToken cancellationToken = default);

    // One page of one list's patients, filtered and sorted. Reads the six lists once when there is no
    // snapshot. Null when the list key is unknown. Throws PatientListRetrievalFailedException when that
    // read fails.
    Task<Paged<CensusPatient>?> GetPageAsync(string facilityId, string listKey, CensusPatientQuery query, CancellationToken cancellationToken = default);

    // Every patient on one list, for a download. Null when the list key is unknown.
    Task<CensusListResult?> GetListAsync(string facilityId, string listKey, CancellationToken cancellationToken = default);

    // All six lists with every patient, in the order the EHR read returned them. Reads the six lists once
    // when there is no snapshot. Throws PatientListRetrievalFailedException when that read fails.
    Task<IReadOnlyList<CensusListResult>> GetListsAsync(string facilityId, CancellationToken cancellationToken = default);

    // Drops the facility's snapshot, because the list ids it was read with changed.
    void Evict(string facilityId);
}

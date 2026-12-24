using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Epic. The census pull's read of a facility's six patient lists, kept briefly so the results table can
// page, filter and sort it without another EHR read per click.
public interface ICensusSnapshotService
{
    // Reads all six lists in one call and keeps them. When a list cannot be read, drops any earlier
    // snapshot and returns the failed list's key with no counts.
    Task<CensusPullOutcome> PullAsync(string facilityId, CancellationToken cancellationToken = default);

    // Drops the facility's snapshot, because the list ids it was read with changed.
    void Evict(string facilityId);
}

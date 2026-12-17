using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;

// Epic's patient-list census configuration (the six FHIR List ids) and the per-list query used by
// the census step's "Validate" preview.
public interface IPatientListGateway
{
    // Reads the facility's six FHIR List ids, keyed by the frontend's CensusListKey strings
    // (admit-lt-24, admit-24-to-48, ...). Empty when no configuration exists yet.
    Task<IReadOnlyDictionary<string, string>> GetConfigurationAsync(string facilityId, CancellationToken cancellationToken = default);

    // Creates or updates the facility's FHIR List configuration from all six ids. Also deletes a
    // stale sFTP configuration for the same facility first, if one exists — Data Acquisition allows
    // only one census acquisition method per facility, so a facility switching from Cerner to Epic
    // would otherwise fail with EntityAlreadyExistsException.
    Task SaveConfigurationAsync(string facilityId, IReadOnlyDictionary<string, string> patientListIds, CancellationToken cancellationToken = default);

    // Deletes the facility's FHIR List configuration if one exists. Called before saving a Cerner
    // sFTP configuration, for the same one-census-method-per-facility reason as above.
    Task DeleteConfigurationIfExistsAsync(string facilityId, CancellationToken cancellationToken = default);

    // The patients currently on one of the six lists, read live from the facility's EHR through Data
    // Acquisition. Empty when the key is unknown or that list is not configured.
    Task<CensusListResult> QueryAsync(string facilityId, string listKey, CancellationToken cancellationToken = default);

    // All six lists in one Data Acquisition round trip, with every patient. Heavy: prefer
    // GetListSummariesAsync for a pull and GetListPageAsync / ReadListAsync for one list's patients.
    Task<IReadOnlyList<CensusListResult>> QueryAllAsync(string facilityId, CancellationToken cancellationToken = default);

    // Each of the six lists' outcome and patient count, without patients. A list the EHR cannot read
    // is reported on its own entry (Found = false) and does not fail the call.
    Task<IReadOnlyList<CensusListSummary>> GetListSummariesAsync(string facilityId, CancellationToken cancellationToken = default);

    // One page of one list's patients: a single EHR read of that list only. Null when the key is
    // unknown or that list is not configured. Throws PatientListRetrievalFailedException (naming the
    // list key) when the EHR cannot read the list.
    Task<Paged<CensusPatient>?> GetListPageAsync(string facilityId, string listKey, int page, int pageSize, CancellationToken cancellationToken = default);

    // Every patient on one list, for a download: a single EHR read of that list only. Null when the
    // key is unknown or that list is not configured.
    Task<CensusListResult?> ReadListAsync(string facilityId, string listKey, CancellationToken cancellationToken = default);
}

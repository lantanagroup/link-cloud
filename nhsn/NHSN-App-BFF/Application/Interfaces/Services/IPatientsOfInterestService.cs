using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// The census step's backend, for the authenticated caller's facility.
public interface IPatientsOfInterestService
{
    // Cerner. Tests the given connection and caches the files it returns for GetSftpFilesAsync.
    Task<ConnectionResult> TestSftpConnectionAsync(SftpConfig config, CancellationToken cancellationToken = default);

    // Cerner. Serves the last TestSftpConnectionAsync's cached result — empty until one has run.
    Task<IReadOnlyList<SftpFile>> GetSftpFilesAsync(CancellationToken cancellationToken = default);

    // Epic. Every patient on one list (one EHR read of that list), for downloads.
    Task<CensusListResult> QueryPatientListAsync(string listKey, CancellationToken cancellationToken = default);

    // Epic. One page of one list's patients (one EHR read of that list). Null when the key is unknown
    // or the list is not configured.
    Task<Paged<CensusPatient>?> GetPatientListPageAsync(string listKey, int page, int pageSize, CancellationToken cancellationToken = default);

    // Epic. All six lists in one call, for the Census step's "Validate" preview.
    Task<IReadOnlyList<CensusListResult>> QueryPatientListsAsync(CancellationToken cancellationToken = default);

    // Cerner. Write-only — never echoed back, and the values are not retained by the BFF either.
    Task SaveSftpCredentialsAsync(SftpCredentialsRequest request, CancellationToken cancellationToken = default);

    Task AcknowledgeCensusAsync(AcknowledgementRequest request, CancellationToken cancellationToken = default);
}

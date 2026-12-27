using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

/// <summary>
/// Cerner's census validation: saves the SFTP location and credentials, reads the census files with
/// those credentials and keeps the result in memory for the results table and download.
/// </summary>
public interface ICernerCensusValidator
{
    /// <summary>
    /// The credentials are passed straight through to Data Acquisition: never stored here, logged or
    /// returned. A file with no patients counts as unreadable.
    /// </summary>
    Task<CernerCensusOutcome> ValidateAsync(string facilityId, PoiTaskValues values, SftpCredentialsRequest credentials, CancellationToken cancellationToken = default);
}

using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

public interface ICernerCensusValidator
{
    Task<CernerCensusOutcome> ValidateAsync(string facilityId, PoiTaskValues values, SftpCredentialsRequest credentials, CancellationToken cancellationToken = default);
}

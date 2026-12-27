using System.Security.Cryptography;
using System.Text;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.Extensions.Caching.Memory;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

public sealed class CernerCensusValidator : ICernerCensusValidator
{
    private readonly PoiTaskHandler _poiHandler;
    private readonly ISftpFileGateway _sftpFileGateway;
    private readonly FacilityMemoryCache<IReadOnlyList<SftpFile>> _sftpFiles;

    public CernerCensusValidator(PoiTaskHandler poiHandler, ISftpFileGateway sftpFileGateway, IMemoryCache cache)
    {
        _poiHandler = poiHandler;
        _sftpFileGateway = sftpFileGateway;
        _sftpFiles = new FacilityMemoryCache<IReadOnlyList<SftpFile>>(
            cache, NhsnAppConstants.Poi.SftpFilesCacheKeyPrefix, NhsnAppConstants.Poi.SftpFilesLifetimeMinutes);
    }

    public async Task<CernerCensusOutcome> ValidateAsync(
        string facilityId,
        PoiTaskValues values,
        SftpCredentialsRequest credentials,
        CancellationToken cancellationToken = default)
    {
        await _poiHandler.SaveSftpLocationAsync(facilityId, values, credentials, cancellationToken);

        var config = PoiTaskHandler.ToSftpConfig(values);
        config.Username = credentials.Username;
        config.Password = credentials.Password;
        var (result, files) = await _sftpFileGateway.TestConnectionWithPreviewAsync(config, cancellationToken);

        if (result.Success)
        {
            _sftpFiles.Set(facilityId, files);
        }
        else
        {
            _sftpFiles.Evict(facilityId);
        }

        var cernerFiles = files
            .Select(file => new CernerCensusFile
            {
                FileName = file.FileName,
                Readable = file.Patients.Count > 0,
                PatientCount = file.Patients.Count,
                Patients = file.Patients
            })
            .ToList();

        return new CernerCensusOutcome
        {
            Result = result,
            Files = cernerFiles,
            AllFilesRead = result.Success && cernerFiles.Count > 0 && cernerFiles.All(file => file.Readable),
            UsernameHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credentials.Username)))
        };
    }
}

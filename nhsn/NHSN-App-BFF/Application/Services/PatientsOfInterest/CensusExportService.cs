using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.PatientsOfInterest;

// Epic census downloads: which columns, which file names and which order. The files themselves are built
// by IExportFileService. The files hold patient names, so the log records only the facility, the list and
// the count.
public sealed class CensusExportService : ICensusExportService
{
    private readonly ICensusSnapshotService _snapshots;
    private readonly IExportFileService _exportFiles;
    private readonly INhsnUserContext _userContext;
    private readonly ILogger<CensusExportService> _logger;

    public CensusExportService(
        ICensusSnapshotService snapshots,
        IExportFileService exportFiles,
        INhsnUserContext userContext,
        ILogger<CensusExportService> logger)
    {
        _snapshots = snapshots;
        _exportFiles = exportFiles;
        _userContext = userContext;
        _logger = logger;
    }

    public async Task<ExportFile?> ExportListAsync(string listKey, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var list = await _snapshots.GetListAsync(facilityId, listKey, cancellationToken);
        if (list is null)
        {
            return null;
        }

        _logger.LogInformation("Census list {ListKey} exported for facility {FacilityId}: {PatientCount} patients.",
            list.ListKey.SanitizeForLog(), facilityId.SanitizeForLog(), list.Patients.Count);

        return ToCsv(list);
    }

    public async Task<ExportFile> ExportAllAsync(CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var lists = await _snapshots.GetListsAsync(facilityId, cancellationToken);

        var slotLists = CensusListKeys.All
            .Select(key => lists.FirstOrDefault(candidate => candidate.ListKey == key))
            .OfType<CensusListResult>()
            .ToList();

        _logger.LogInformation("All census lists exported for facility {FacilityId}: {PatientCount} patients.",
            facilityId.SanitizeForLog(), slotLists.Sum(list => list.Patients.Count));

        return _exportFiles.BuildZip(NhsnAppConstants.Poi.ExportAllFileName, slotLists.Select(ToCsv), cancellationToken);
    }

    private ExportFile ToCsv(CensusListResult list) =>
        _exportFiles.BuildCsv(
            $"{NhsnAppConstants.Poi.ExportFileNamePrefix}{list.ListKey}{NhsnAppConstants.CsvFormat.Extension}",
            NhsnAppConstants.Poi.ExportHeaders,
            list.Patients.Select(patient => (IReadOnlyList<string?>)[patient.Id, patient.LastName, patient.FirstName]));
}

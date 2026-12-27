using System.Text.Json.Nodes;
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
    private readonly ILocalizationResourceService _localization;
    private readonly INhsnUserContext _userContext;
    private readonly FacilityMemoryCache<IReadOnlyList<SftpFile>> _sftpFiles;
    private readonly ILogger<CensusExportService> _logger;

    public CensusExportService(
        ICensusSnapshotService snapshots,
        IExportFileService exportFiles,
        ILocalizationResourceService localization,
        INhsnUserContext userContext,
        FacilityMemoryCache<IReadOnlyList<SftpFile>> sftpFiles,
        ILogger<CensusExportService> logger)
    {
        _snapshots = snapshots;
        _exportFiles = exportFiles;
        _localization = localization;
        _userContext = userContext;
        _sftpFiles = sftpFiles;
        _logger = logger;
    }

    public async Task<ExportFile?> ExportListAsync(string listKey, string? locale, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var list = await _snapshots.GetListAsync(facilityId, listKey, cancellationToken);
        if (list is null)
        {
            return null;
        }

        _logger.LogInformation("Census list {ListKey} exported for facility {FacilityId}: {PatientCount} patients.",
            list.ListKey.SanitizeForLog(), facilityId.SanitizeForLog(), list.Patients.Count);

        return ToCsv(list, await HeadersAsync(locale, false, cancellationToken));
    }

    public async Task<ExportFile?> ExportSftpFileAsync(string fileName, string? locale, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var file = _sftpFiles.Get(facilityId)?.FirstOrDefault(candidate => candidate.FileName == fileName);
        if (file is null)
        {
            return null;
        }

        _logger.LogInformation("Census file exported for facility {FacilityId}: {PatientCount} patients.",
            facilityId.SanitizeForLog(), file.Patients.Count);

        return ToCsv(file, await HeadersAsync(locale, true, cancellationToken));
    }

    public async Task<ExportFile?> ExportAllSftpFilesAsync(string? locale, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var files = _sftpFiles.Get(facilityId);
        if (files is null || files.Count == 0)
        {
            return null;
        }

        _logger.LogInformation("All census files exported for facility {FacilityId}: {PatientCount} patients.",
            facilityId.SanitizeForLog(), files.Sum(file => file.Patients.Count));

        var headers = await HeadersAsync(locale, true, cancellationToken);
        return _exportFiles.BuildZip(NhsnAppConstants.Poi.ExportAllFilesFileName, files.Select(file => ToCsv(file, headers)), cancellationToken);
    }

    public async Task<ExportFile> ExportAllAsync(string? locale, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var lists = await _snapshots.GetListsAsync(facilityId, cancellationToken);

        var slotLists = CensusListKeys.All
            .Select(key => lists.FirstOrDefault(candidate => candidate.ListKey == key))
            .OfType<CensusListResult>()
            .ToList();

        _logger.LogInformation("All census lists exported for facility {FacilityId}: {PatientCount} patients.",
            facilityId.SanitizeForLog(), slotLists.Sum(list => list.Patients.Count));

        var headers = await HeadersAsync(locale, false, cancellationToken);
        return _exportFiles.BuildZip(NhsnAppConstants.Poi.ExportAllFileName, slotLists.Select(list => ToCsv(list, headers)), cancellationToken);
    }

    // The locale's header text, or English when there is no locale or the BFF has no text for it. Cerner
    // files add an admit date column.
    private async Task<IReadOnlyList<string>> HeadersAsync(string? locale, bool withAdmitDate, CancellationToken cancellationToken)
    {
        var keys = withAdmitDate ? [.. NhsnAppConstants.Poi.ExportHeaderKeys, NhsnAppConstants.Poi.ExportAdmitDateHeaderKey] : NhsnAppConstants.Poi.ExportHeaderKeys;
        IReadOnlyList<string> english = withAdmitDate ? [.. NhsnAppConstants.Poi.ExportHeaders, NhsnAppConstants.Poi.ExportAdmitDateHeader] : NhsnAppConstants.Poi.ExportHeaders;
        if (string.IsNullOrWhiteSpace(locale))
        {
            return english;
        }

        var resource = await _localization.GetNamespaceAsync(locale, NhsnAppConstants.Poi.ExportLocalizationNamespace, cancellationToken);
        if (resource.Status != LocalizationResourceStatus.Ok || resource.JsonPayload is null)
        {
            return english;
        }

        var group = JsonNode.Parse(resource.JsonPayload)?[NhsnAppConstants.Poi.ExportHeadersGroup]?["headers"];
        var headers = keys.Select(key => (string?)group?[key]).ToList();
        return headers.Any(string.IsNullOrEmpty) ? english : headers.Select(header => header!).ToList();
    }

    private ExportFile ToCsv(SftpFile file, IReadOnlyList<string> headers) =>
        _exportFiles.BuildCsv(
            $"{NhsnAppConstants.Poi.ExportFileNamePrefix}{Path.GetFileNameWithoutExtension(file.FileName)}{NhsnAppConstants.CsvFormat.Extension}",
            headers,
            file.Patients.Select(patient => (IReadOnlyList<string?>)[patient.Id, patient.LastName, patient.FirstName, patient.AdmitDate?.ToString(NhsnAppConstants.Poi.ExportAdmitDateFormat)]));

    private ExportFile ToCsv(CensusListResult list, IReadOnlyList<string> headers) =>
        _exportFiles.BuildCsv(
            $"{NhsnAppConstants.Poi.ExportFileNamePrefix}{list.ListKey}{NhsnAppConstants.CsvFormat.Extension}",
            headers,
            list.Patients.Select(patient => (IReadOnlyList<string?>)[patient.Id, patient.LastName, patient.FirstName]));
}

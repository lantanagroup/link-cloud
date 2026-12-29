using System.IO.Compression;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Session;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.DownloadConstants;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

public sealed class WorksheetHslocCodesService : IWorksheetHslocCodesService
{
    private static readonly string[] FullWorksheets = [EpicFullWorksheet, CernerFullWorksheet];
    private const string TemporaryFileSuffix = ".tmp";
    private static readonly SemaphoreSlim WriteLock = new(1, 1);

    private readonly IReferenceDataService _referenceData;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<WorksheetHslocCodesService> _logger;

    public WorksheetHslocCodesService(
        IReferenceDataService referenceData,
        IWebHostEnvironment environment,
        ILogger<WorksheetHslocCodesService> logger)
    {
        _referenceData = referenceData;
        _environment = environment;
        _logger = logger;
    }

    public async Task<HslocCodesUpdateResult> UpdateAsync(CancellationToken cancellationToken = default)
    {
        var codes = await _referenceData.GetHslocCodesAsync(cancellationToken);
        if (codes.Count == 0)
        {
            _logger.LogWarning("Normalization returned no active HSLOC codes; worksheet templates left unchanged.");
            return new HslocCodesUpdateResult(HslocCodesUpdateStatus.NoCodes);
        }

        await WriteLock.WaitAsync(cancellationToken);
        try
        {
            var updated = new List<(string Path, byte[] Content)>();
            foreach (var worksheet in FullWorksheets)
            {
                var path = LocaleFallback.CombineUnderRoot(
                    _environment.ContentRootPath, NhsnAppConstants.StaticAssetsDirectory, WorksheetsDirectory, worksheet);
                if (path is null || !File.Exists(path))
                {
                    _logger.LogError("Worksheet template is missing from StaticAssets. Worksheet={Worksheet}", worksheet);
                    return new HslocCodesUpdateResult(HslocCodesUpdateStatus.WorksheetsUnavailable);
                }

                using var package = new MemoryStream();
                package.Write(await File.ReadAllBytesAsync(path, cancellationToken));
                using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
                {
                    if (!HslocCodeSheet.Replace(archive, codes))
                    {
                        _logger.LogError("Worksheet template has no HSLOC code tab. Worksheet={Worksheet}; Tab={Tab}", worksheet, NhsnAppConstants.HslocCodesSheet);
                        return new HslocCodesUpdateResult(HslocCodesUpdateStatus.WorksheetsUnavailable);
                    }
                }

                updated.Add((path, package.ToArray()));
            }

            foreach (var (path, content) in updated)
            {
                var temporaryPath = path + TemporaryFileSuffix;
                await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
                File.Move(temporaryPath, path, overwrite: true);
            }

            _logger.LogInformation("Worksheet HSLOC codes updated. Codes={CodeCount}; Worksheets={Worksheets}", codes.Count, string.Join(",", FullWorksheets));
            return new HslocCodesUpdateResult(HslocCodesUpdateStatus.Ok, codes.Count, FullWorksheets);
        }
        finally
        {
            WriteLock.Release();
        }
    }
}

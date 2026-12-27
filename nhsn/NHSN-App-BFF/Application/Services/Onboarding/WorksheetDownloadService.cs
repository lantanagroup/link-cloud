using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using ClosedXML.Excel;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Downloads;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Worksheets;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Session;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Worksheets;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Options;
using static LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.DownloadConstants;
using Tabs = LantanaGroup.Link.Nhsn.App.Bff.Settings.NhsnAppConstants.WorksheetTabs;
using TextIds = LantanaGroup.Link.Nhsn.App.Bff.Settings.NhsnAppConstants.WorksheetTextIds;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

public sealed class WorksheetDownloadService : IWorksheetDownloadService
{
    private sealed record FullWorksheet(string FileName, string TextId);

    private sealed record WorksheetEntry(string DownloadName, string[]? Tabs, bool SameForEveryVendor);

    private static readonly FullWorksheet EpicFull = new(EpicFullWorksheet, TextIds.FullWorksheetEpic);
    private static readonly FullWorksheet CernerFull = new(CernerFullWorksheet, TextIds.FullWorksheetCerner);

    private static readonly Dictionary<string, WorksheetEntry> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        [WorksheetIds.Full] = new(FullWorksheetName, null, SameForEveryVendor: false),
        [WorksheetIds.ServerConnection] = new(ServerConnectionWorksheetName, [Tabs.ServerInfo], SameForEveryVendor: true),
        [WorksheetIds.HslocMappings] = new(HslocWorksheetName, [Tabs.Hsloc, NhsnAppConstants.HslocCodesSheet], SameForEveryVendor: true),
        [WorksheetIds.EncounterMappings] = new(EncounterWorksheetName, [Tabs.EncounterMappings], SameForEveryVendor: true),
        [WorksheetIds.PatientsOfInterest] = new(PatientsOfInterestWorksheetName, [Tabs.PatientsOfInterest], SameForEveryVendor: false),
        [WorksheetIds.FacilityIdentity] = new(FacilityIdentityWorksheetName, [Tabs.FacilityIdentity], SameForEveryVendor: false)
    };

    private static readonly JsonSerializerOptions TextJsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly OnboardingTaskStore _store;
    private readonly IOptionsMonitor<LocalizationSettings> _localizationSettings;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<WorksheetDownloadService> _logger;

    public WorksheetDownloadService(
        OnboardingTaskStore store,
        IOptionsMonitor<LocalizationSettings> localizationSettings,
        IWebHostEnvironment environment,
        ILogger<WorksheetDownloadService> logger)
    {
        _store = store;
        _localizationSettings = localizationSettings;
        _environment = environment;
        _logger = logger;
    }

    public async Task<WorksheetDownloadResult> GetAsync(string worksheetId, string? locale, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(worksheetId) || !Catalog.TryGetValue(worksheetId, out var entry))
        {
            return new WorksheetDownloadResult(WorksheetDownloadStatus.UnknownWorksheet);
        }

        var requestedLocale = string.IsNullOrWhiteSpace(locale) ? NhsnAppConstants.DefaultLocale : locale;
        if (!LocaleFallback.IsValidLocale(requestedLocale))
        {
            return new WorksheetDownloadResult(WorksheetDownloadStatus.InvalidLocale);
        }

        var full = await FullWorksheetForAsync(entry, cancellationToken);
        if (full is null)
        {
            return new WorksheetDownloadResult(WorksheetDownloadStatus.VendorNotSelected);
        }

        var templatePath = LocaleFallback.CombineUnderRoot(
            _environment.ContentRootPath, NhsnAppConstants.StaticAssetsDirectory, WorksheetsDirectory, full.FileName);
        if (templatePath is null || !File.Exists(templatePath))
        {
            _logger.LogError("Onboarding worksheet is missing from StaticAssets. Worksheet={Worksheet}", full.FileName);
            return new WorksheetDownloadResult(WorksheetDownloadStatus.AssetsUnavailable);
        }

        var text = await LoadTextAsync(full.TextId, requestedLocale, cancellationToken);
        if (text.Status != WorksheetDownloadStatus.Ok)
        {
            return new WorksheetDownloadResult(text.Status);
        }

        var templateBytes = await File.ReadAllBytesAsync(templatePath, cancellationToken);
        var content = Fill(full.TextId, templateBytes, text.Sheets, text.Locale!, entry.Tabs);
        if (content is null)
        {
            return new WorksheetDownloadResult(WorksheetDownloadStatus.MalformedText);
        }

        _logger.LogInformation("Onboarding worksheet served. Worksheet={WorksheetId} StoredFile={StoredFile} Locale={Locale}",
            HtmlInputSanitizer.SanitizeAndRemove(worksheetId), full.FileName, text.Locale);
        return new WorksheetDownloadResult(WorksheetDownloadStatus.Ok, content, entry.DownloadName, text.Locale);
    }

    private async Task<FullWorksheet?> FullWorksheetForAsync(WorksheetEntry entry, CancellationToken cancellationToken)
    {
        var vendor = await _store.GetVendorAsync(cancellationToken);
        return vendor switch
        {
            EhrVendor.Epic => EpicFull,
            EhrVendor.Cerner => CernerFull,
            _ => entry.SameForEveryVendor ? EpicFull : null
        };
    }

    private async Task<LoadedText> LoadTextAsync(string textId, string locale, CancellationToken cancellationToken)
    {
        var textRoot = LocaleFallback.ResolveResourceDirectory(_localizationSettings.CurrentValue.ResourceDirectory, _environment.ContentRootPath);
        var fileName = textId + NhsnAppConstants.WorksheetTextExtension;

        var english = await ReadTextAsync(textRoot, NhsnAppConstants.DefaultLocale, fileName, textId, cancellationToken);
        if (english.Status != WorksheetDownloadStatus.Ok)
        {
            return LoadedText.Failed(english.Status);
        }

        if (english.Text is null)
        {
            _logger.LogError("Default worksheet text was not found. Worksheet={TextId}; Locale={Locale}", textId, NhsnAppConstants.DefaultLocale);
            return LoadedText.Failed(WorksheetDownloadStatus.AssetsUnavailable);
        }

        var sheets = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Merge(sheets, english.Text);

        if (string.Equals(locale, NhsnAppConstants.DefaultLocale, StringComparison.OrdinalIgnoreCase))
        {
            return new LoadedText(WorksheetDownloadStatus.Ok, sheets, NhsnAppConstants.DefaultLocale);
        }

        var requested = await ReadTextAsync(textRoot, locale, fileName, textId, cancellationToken);
        if (requested.Status != WorksheetDownloadStatus.Ok)
        {
            return LoadedText.Failed(requested.Status);
        }

        if (requested.Text is null)
        {
            return new LoadedText(WorksheetDownloadStatus.Ok, sheets, NhsnAppConstants.DefaultLocale);
        }

        Merge(sheets, requested.Text);
        return new LoadedText(WorksheetDownloadStatus.Ok, sheets, locale);
    }

    private async Task<(WorksheetDownloadStatus Status, WorksheetText? Text)> ReadTextAsync(
        string textRoot, string locale, string fileName, string textId, CancellationToken cancellationToken)
    {
        var filePath = LocaleFallback.CombineUnderRoot(textRoot, locale, NhsnAppConstants.WorksheetTextDirectory, fileName);
        if (filePath is null || !File.Exists(filePath))
        {
            return (WorksheetDownloadStatus.Ok, null);
        }

        try
        {
            await using var stream = File.OpenRead(filePath);
            var text = await JsonSerializer.DeserializeAsync<WorksheetText>(stream, TextJsonOptions, cancellationToken);
            if (text is null)
            {
                _logger.LogError("Worksheet text is empty. Worksheet={TextId}; Locale={Locale}", textId, HtmlInputSanitizer.SanitizeAndRemove(locale));
                return (WorksheetDownloadStatus.MalformedText, null);
            }

            return (WorksheetDownloadStatus.Ok, text);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Worksheet text is not valid JSON. Worksheet={TextId}; Locale={Locale}", textId, HtmlInputSanitizer.SanitizeAndRemove(locale));
            return (WorksheetDownloadStatus.MalformedText, null);
        }
    }

    private static void Merge(Dictionary<string, Dictionary<string, string>> sheets, WorksheetText text)
    {
        foreach (var (sheetName, cells) in text.Sheets)
        {
            if (!sheets.TryGetValue(sheetName, out var merged))
            {
                merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sheets[sheetName] = merged;
            }

            foreach (var (address, value) in cells)
            {
                merged[address] = value;
            }
        }
    }

    private byte[]? Fill(string textId, byte[] templateBytes, IReadOnlyDictionary<string, Dictionary<string, string>> sheets, string locale, string[]? tabs)
    {
        using var package = new MemoryStream();
        package.Write(templateBytes);

        using (var archive = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var (sheetName, cells) in sheets)
            {
                var entryName = XlsxWorkbookParts.FindWorksheetEntryName(archive, sheetName);
                var sheet = entryName is null ? null : XlsxWorkbookParts.Load(archive, entryName);
                if (sheet is null)
                {
                    _logger.LogError("Worksheet text names a tab the template does not have. Worksheet={TextId}; Tab={Tab}", textId, sheetName);
                    return null;
                }

                var cellsByAddress = sheet.Descendants(XlsxWorkbookParts.Main + "c")
                    .Where(cell => cell.Attribute("r") is not null)
                    .GroupBy(cell => (string)cell.Attribute("r")!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

                foreach (var (address, value) in cells)
                {
                    if (!XLHelper.IsValidA1Address(address))
                    {
                        _logger.LogError("Worksheet text names a cell that is not an A1 address. Worksheet={TextId}; Tab={Tab}; Address={Address}", textId, sheetName, address);
                        return null;
                    }

                    if (!cellsByAddress.TryGetValue(address, out var cell))
                    {
                        _logger.LogError("Worksheet text names a cell the template has no content in. Worksheet={TextId}; Tab={Tab}; Address={Address}", textId, sheetName, address);
                        return null;
                    }

                    if (cell.Element(XlsxWorkbookParts.Main + "f") is not null)
                    {
                        _logger.LogError("Worksheet text names a formula cell. Worksheet={TextId}; Tab={Tab}; Address={Address}", textId, sheetName, address);
                        return null;
                    }

                    XlsxWorkbookParts.SetInlineText(cell, value);
                }

                XlsxWorkbookParts.Save(archive, entryName!, sheet);
                XlsxTableHeaders.Sync(archive, entryName!, sheet);
            }

            RecordLocale(archive, locale);

            if (tabs is null)
            {
                XlsxSheetPruner.SelectTab(archive, Tabs.ServerInfo);
            }

            if (tabs is not null && !XlsxSheetPruner.KeepOnly(archive, tabs))
            {
                _logger.LogError("Worksheet template has none of the tabs to keep. Worksheet={TextId}; Tabs={Tabs}", textId, string.Join(",", tabs));
                return null;
            }
        }

        return package.ToArray();
    }

    private static void RecordLocale(ZipArchive archive, string locale)
    {
        var entryName = XlsxWorkbookParts.FindWorksheetEntryName(archive, NhsnAppConstants.WorksheetMetaSheet);
        var meta = entryName is null ? null : XlsxWorkbookParts.Load(archive, entryName);
        if (meta is null)
        {
            return;
        }

        var sharedStrings = XlsxWorkbookParts.LoadSharedStrings(archive);
        foreach (var row in meta.Descendants(XlsxWorkbookParts.Main + "row"))
        {
            var rowCells = row.Elements(XlsxWorkbookParts.Main + "c").ToList();
            var key = rowCells.FirstOrDefault(cell => ColumnOf(cell) == NhsnAppConstants.WorksheetMetaKeyColumn);
            if (key is null || !string.Equals(XlsxWorkbookParts.CellText(key, sharedStrings), NhsnAppConstants.WorksheetMetaLocaleKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = rowCells.FirstOrDefault(cell => ColumnOf(cell) == NhsnAppConstants.WorksheetMetaValueColumn);
            if (value is null)
            {
                value = new XElement(XlsxWorkbookParts.Main + "c", new XAttribute("r", NhsnAppConstants.WorksheetMetaValueColumn + (string?)row.Attribute("r")));
                key.AddAfterSelf(value);
            }

            XlsxWorkbookParts.SetInlineText(value, locale);
            XlsxWorkbookParts.Save(archive, entryName!, meta);
            return;
        }
    }

    private static string ColumnOf(XElement cell) =>
        new(((string?)cell.Attribute("r") ?? string.Empty).TakeWhile(char.IsLetter).ToArray());

    private sealed record LoadedText(WorksheetDownloadStatus Status, IReadOnlyDictionary<string, Dictionary<string, string>> Sheets, string? Locale)
    {
        public static LoadedText Failed(WorksheetDownloadStatus status) => new(status, new Dictionary<string, Dictionary<string, string>>(), null);
    }
}

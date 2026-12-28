using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Normalization;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Shared.Application.Models.Requests;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Terminology;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Reference;

// BFF-owned reference data: the vendor profiles and the time zone list. Encounter codes and
// HSLOC codes are read live from Terminology and Normalization respectively — see
// GetEncounterCodesAsync/LookupEncounterCodeAsync and GetHslocCodesAsync.
public sealed class ReferenceDataService : IReferenceDataService
{
    private const string NormalizationServiceName = "Normalization";
    private const string TerminologyServiceName = "Terminology";

    private static readonly JsonSerializerOptions FhirJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly INormalizationServiceClient _normalizationClient;
    private readonly ITerminologyServiceClient _terminologyClient;
    private readonly EncounterCodeSettings _encounterCodeSettings;
    private readonly ILogger<ReferenceDataService> _logger;

    public ReferenceDataService(
        INormalizationServiceClient normalizationClient,
        ITerminologyServiceClient terminologyClient,
        IOptions<EncounterCodeSettings> encounterCodeSettings,
        ILogger<ReferenceDataService> logger)
    {
        _normalizationClient = normalizationClient;
        _terminologyClient = terminologyClient;
        _encounterCodeSettings = encounterCodeSettings.Value;
        _logger = logger;
    }

    private static readonly (string Id, string Label)[] UsTimezoneDefinitions =
    {
        ("America/New_York", "Eastern Time"),
        ("America/Detroit", "Eastern Time"),
        ("America/Kentucky/Louisville", "Eastern Time"),
        ("America/Kentucky/Monticello", "Eastern Time"),
        ("America/Indiana/Indianapolis", "Eastern Time"),
        ("America/Indiana/Vincennes", "Eastern Time"),
        ("America/Indiana/Winamac", "Eastern Time"),
        ("America/Indiana/Marengo", "Eastern Time"),
        ("America/Indiana/Petersburg", "Eastern Time"),
        ("America/Indiana/Vevay", "Eastern Time"),
        ("America/Indiana/Tell_City", "Central Time"),
        ("America/Indiana/Knox", "Central Time"),
        ("America/Chicago", "Central Time"),
        ("America/Menominee", "Central Time"),
        ("America/North_Dakota/Center", "Central Time"),
        ("America/North_Dakota/New_Salem", "Central Time"),
        ("America/North_Dakota/Beulah", "Central Time"),
        ("America/Denver", "Mountain Time"),
        ("America/Boise", "Mountain Time"),
        ("America/Phoenix", "Mountain Time (no DST)"),
        ("America/Los_Angeles", "Pacific Time"),
        ("America/Anchorage", "Alaska Time"),
        ("America/Juneau", "Alaska Time"),
        ("America/Sitka", "Alaska Time"),
        ("America/Metlakatla", "Alaska Time"),
        ("America/Yakutat", "Alaska Time"),
        ("America/Nome", "Alaska Time"),
        ("America/Adak", "Hawaii-Aleutian Time"),
        ("Pacific/Honolulu", "Hawaii Time (no DST)"),
        ("America/Puerto_Rico", "Atlantic Time (Puerto Rico / US Virgin Islands)"),
        ("Pacific/Guam", "Chamorro Time (Guam)"),
        ("Pacific/Saipan", "Chamorro Time (N. Mariana Islands)"),
        ("Pacific/Pago_Pago", "Samoa Time (American Samoa)")
    };

    public IReadOnlyList<VendorProfile> GetVendorProfiles() => VendorProfileCatalog.All;

    public IReadOnlyList<TimezoneResponse> GetTimezones() => BuildTimezones();

    private const int MaxPageSize = 100;

    // Reads encounter codes from Terminology for each configured code system, page by page, up to a
    // fixed page cap per system. Systems with a blank URL are skipped, and one Terminology has not loaded
    // is logged and skipped.
    public async Task<IReadOnlyList<EncounterCode>> GetEncounterCodesAsync(CancellationToken cancellationToken = default)
    {
        var codes = new List<EncounterCode>();

        foreach (var (system, codeSystemUrl) in _encounterCodeSettings.CodeSystemUrls)
        {
            if (string.IsNullOrWhiteSpace(codeSystemUrl))
            {
                continue;
            }

            var pageNumber = 1;
            var maxPages = 10;
            long totalPages;
            do
            {
                var response = await _terminologyClient.SearchCodesAsync(
                    codeSystem: codeSystemUrl,
                    pageNumber: pageNumber,
                    pageSize: MaxPageSize,
                    cancellationToken: cancellationToken);
                var page = LinkResponseHandler.Optional(response, TerminologyServiceName, nameof(GetEncounterCodesAsync));
                if (page is null)
                {
                    _logger.LogInformation(
                        "No CodeSystem loaded in Terminology for encounter code system {System} (url {Url}); skipping.", system, codeSystemUrl);
                    break;
                }

                codes.AddRange(page.Records.Select(ToEncounterCode));

                totalPages = page.Metadata.TotalPages;

                _logger.LogInformation(
                        "Completed {system} terminology code request for page {pageNumber}", system, pageNumber);

                pageNumber++;
            } while (pageNumber <= maxPages);
        }

        return codes;
    }

    // Returns one page of encounter codes, optionally filtered by search text and code system.
    // Only configured code systems are queried, so `system` (a label such as "CPT", or the url) cannot
    // point Terminology at an arbitrary url; an unconfigured one matches nothing. A system whose own label
    // matches the search is read without a text filter. A search that starts with a system label and a
    // space, such as "CPT 992", reads that system only and searches for the rest; a rest too short for
    // Terminology leaves the system unfiltered. When several systems match they are paged as one
    // list: each is counted with a one-row call to find which systems fall inside the requested window,
    // then only those rows are fetched.
    public async Task<PagedConfigModel<EncounterCode>> GetEncounterCodePageAsync(
        string? search, string? system, int pageNumber, int? pageSize = null, CancellationToken cancellationToken = default)
    {
        var size = pageSize ?? PagingRequest.DefaultPageSize;

        var named = _encounterCodeSettings.CodeSystemUrls.Keys
            .FirstOrDefault(label => search?.StartsWith(label + " ", StringComparison.OrdinalIgnoreCase) == true);
        var rest = named is null ? null : search![named.Length..].Trim();

        var systems = _encounterCodeSettings.CodeSystemUrls
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Value))
            .Where(entry => system is null
                || string.Equals(entry.Key, system, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.Value, system, StringComparison.OrdinalIgnoreCase))
            .Where(entry => named is null || entry.Key == named)
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => (
                Url: entry.Value,
                Search: rest is not null
                    ? rest.Length >= FieldValidationRules.EncounterCodeSearchMinLength ? rest : null
                    : search is not null && entry.Key.Contains(search, StringComparison.OrdinalIgnoreCase) ? null : search))
            .ToList();

        if (systems.Count == 0)
        {
            return EmptyEncounterCodePage(size, pageNumber);
        }

        if (systems.Count == 1)
        {
            var body = await SearchEncounterCodesAsync(systems[0].Url, systems[0].Search, pageNumber, size, cancellationToken);
            return body is null
                ? EmptyEncounterCodePage(size, pageNumber)
                : new PagedConfigModel<EncounterCode>(body.Records.Select(ToEncounterCode).ToList(), body.Metadata);
        }

        var totals = await Task.WhenAll(systems.Select(async entry =>
            (await SearchEncounterCodesAsync(entry.Url, entry.Search, 1, 1, cancellationToken))?.Metadata.TotalCount ?? 0));

        var windowStart = (long)(pageNumber - 1) * size;
        var windowEnd = windowStart + size;
        var records = new List<EncounterCode>(size);
        long systemStart = 0;

        for (var i = 0; i < systems.Count; i++)
        {
            var systemEnd = systemStart + totals[i];
            var from = Math.Max(windowStart, systemStart) - systemStart;
            var to = Math.Min(windowEnd, systemEnd) - systemStart;
            systemStart = systemEnd;
            if (from >= to)
            {
                continue;
            }

            for (var page = (int)(from / size) + 1; page <= (int)((to - 1) / size) + 1; page++)
            {
                var body = await SearchEncounterCodesAsync(systems[i].Url, systems[i].Search, page, size, cancellationToken);
                if (body is null)
                {
                    break;
                }

                var firstIndex = (long)(page - 1) * size;
                records.AddRange(body.Records
                    .Where((_, row) => firstIndex + row >= from && firstIndex + row < to)
                    .Select(ToEncounterCode));
            }
        }

        return new PagedConfigModel<EncounterCode>(records, new PaginationMetadata(size, pageNumber, totals.Sum()));
    }

    // Runs one Terminology search over a single code system. Terminology answers 400 (not 404) when the
    // code system is absent; that case yields null (logged) rather than failing the whole list, while any
    // other 400, such as a too-short search, is a real error.
    private async Task<PagedConfigModel<TerminologyCodeModel>?> SearchEncounterCodesAsync(
        string codeSystemUrl, string? search, int pageNumber, int pageSize, CancellationToken cancellationToken)
    {
        var response = await _terminologyClient.SearchCodesAsync(
            search: search,
            codeSystem: codeSystemUrl,
            pageNumber: pageNumber,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

        var page = LinkResponseHandler.OptionalOrBadRequestContaining(
            response, "is loaded with the URI", TerminologyServiceName, nameof(GetEncounterCodePageAsync));
        if (page is null)
        {
            _logger.LogWarning(
                "No CodeSystem is loaded in Terminology for encounter code system url {Url}; treating it as empty.", codeSystemUrl);
        }

        return page;
    }

    private static PagedConfigModel<EncounterCode> EmptyEncounterCodePage(int pageSize, int pageNumber) =>
        new([], new PaginationMetadata(pageSize, pageNumber, 0));

    private static EncounterCode ToEncounterCode(TerminologyCodeModel record) => new()
    {
        System = record.System,
        Code = record.Code,
        Display = record.Display,
        Category = null,
        CategoryName = null
    };

    // Looks up one code in a code system through Terminology and returns its display, name and version,
    // or null when the code is not found or has no display.
    public async Task<EncounterCodeDetail?> LookupEncounterCodeAsync(string system, string code, CancellationToken cancellationToken = default)
    {
        var response = await _terminologyClient.LookupCodeInCodeSystemAsync(system: system, code: code, cancellationToken: cancellationToken);
        var body = LinkResponseHandler.Optional<string>(response, TerminologyServiceName, nameof(LookupEncounterCodeAsync));
        if (body is null)
        {
            return null;
        }

        var parameters = DeserializeFhir<ParametersJson>(body, TerminologyServiceName, nameof(LookupEncounterCodeAsync));
        var display = parameters?.Parameter?.FirstOrDefault(p => p.Name == "display")?.ValueString;
        if (string.IsNullOrWhiteSpace(display))
        {
            return null;
        }

        return new EncounterCodeDetail
        {
            System = system,
            Code = code,
            Display = display,
            Name = parameters?.Parameter?.FirstOrDefault(p => p.Name == "name")?.ValueString,
            Version = parameters?.Parameter?.FirstOrDefault(p => p.Name == "version")?.ValueString
        };
    }

    private static T? DeserializeFhir<T>(string json, string service, string operation) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, FhirJsonOptions);
        }
        catch (JsonException ex)
        {
            throw new LinkServiceException(service, operation, 0, null, json, null, ex);
        }
    }

    // Reads the NHSN HSLOC reference vocabulary live from Normalization. Normalization's HSLOC entity has
    // no Category, Type, Definition or FacilityTypes, so those stay null; only Code and Display are set.
    // Rows missing a code or any description are logged and skipped.
    public async Task<IReadOnlyList<HslocCode>> GetHslocCodesAsync(CancellationToken cancellationToken = default)
    {
        var response = await _normalizationClient.GetHslocCodesAsync(includeInactive: false, cancellationToken: cancellationToken);
        var rows = LinkResponseHandler.OptionalFromRawBody<List<HslocReferenceCodeJson>>(response, NormalizationServiceName, nameof(GetHslocCodesAsync))
                   ?? [];

        return ToHslocCodes(rows);
    }

    public async Task<PagedConfigModel<HslocCode>> GetHslocCodesPageAsync(
        string? search, int pageNumber, int? pageSize = null, CancellationToken cancellationToken = default)
    {
        var response = pageSize is { } size
            ? await _normalizationClient.SearchHslocCodesAsync(
                search, includeInactive: false, pageNumber, size, cancellationToken)
            : await _normalizationClient.SearchHslocCodesAsync(
                search, includeInactive: false, pageNumber: pageNumber, cancellationToken: cancellationToken);
        var page = LinkResponseHandler.OptionalFromRawBody<PagedConfigModel<HslocReferenceCodeJson>>(
            response, NormalizationServiceName, nameof(GetHslocCodesPageAsync));

        return new PagedConfigModel<HslocCode>(
            ToHslocCodes(page?.Records ?? []),
            page?.Metadata ?? new PaginationMetadata(pageSize ?? PagingRequest.DefaultPageSize, pageNumber, 0));
    }

    private List<HslocCode> ToHslocCodes(IReadOnlyCollection<HslocReferenceCodeJson> rows)
    {
        var codes = new List<HslocCode>(rows.Count);
        foreach (var row in rows)
        {
            var display = string.IsNullOrWhiteSpace(row.ShortDescription) ? row.LongDescription : row.ShortDescription;

            if (string.IsNullOrWhiteSpace(row.HSLOCCode) || string.IsNullOrWhiteSpace(display))
            {
                _logger.LogWarning(
                    "Skipping HSLOC reference code {Id}: missing required field(s) (HSLOCCode={HSLOCCode}, ShortDescription={ShortDescription}, LongDescription={LongDescription}).",
                    row.Id, row.HSLOCCode, row.ShortDescription, row.LongDescription);
                continue;
            }

            codes.Add(new HslocCode
            {
                Code = row.HSLOCCode,
                Display = display,
                CdcLabel = string.IsNullOrWhiteSpace(row.CDCCode) ? null : row.CDCCode
            });
        }

        return codes;
    }

    // Builds the US time zone list with each zone's current UTC offset, ordered from the most negative
    // offset to the most positive; zones sharing an offset keep their declared order.
    private static IReadOnlyList<TimezoneResponse> BuildTimezones()
    {
        var now = DateTimeOffset.UtcNow;

        return UsTimezoneDefinitions
            .Select(zone =>
            {
                var offset = TimeZoneInfo.FindSystemTimeZoneById(zone.Id).GetUtcOffset(now);
                return new TimezoneResponse
                {
                    Id = zone.Id,
                    DisplayName = $"{zone.Id} — (UTC{FormatOffset(offset)}) {zone.Label}",
                    BaseUtcOffset = offset
                };
            })
            .OrderBy(zone => zone.BaseUtcOffset)
            .ToArray();
    }

    // Formats a UTC offset as a sign followed by hh:mm, for example -05:00.
    private static string FormatOffset(TimeSpan offset) =>
        $"{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration():hh\\:mm}";
}

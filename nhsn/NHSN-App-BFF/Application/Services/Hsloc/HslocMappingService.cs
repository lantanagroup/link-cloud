using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Hsloc;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Normalization;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Link;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Models.Integration.Normalization;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Hsloc;

public sealed class HslocMappingService : IHslocMappingService
{
    private const string ServiceName = "Normalization";
    private const string LocalCodeSystem = "Location";

    private const int SearchPageSize = 100;

    private readonly INormalizationServiceClient _normalizationClient;
    private readonly INhsnUserContext _userContext;
    private readonly ILogger<HslocMappingService> _logger;

    public HslocMappingService(
        INormalizationServiceClient normalizationClient,
        INhsnUserContext userContext,
        ILogger<HslocMappingService> logger)
    {
        _normalizationClient = normalizationClient;
        _userContext = userContext;
        _logger = logger;
    }

    public async Task<IReadOnlyList<HslocMapping>> GetAsync(CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();
        var rows = await SearchAllMappingsAsync(facilityId, cancellationToken);

        var mappings = new List<HslocMapping>(rows.Count);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.LocalCode) || string.IsNullOrWhiteSpace(row.HSLOCCode))
            {
                _logger.LogWarning(
                    "Skipping HSLOC mapping {MappingId} for facility {FacilityId}: missing required field(s) (LocalCode={LocalCode}, HSLOCCode={HSLOCCode}).",
                    row.Id, facilityId, row.LocalCode, row.HSLOCCode);
                continue;
            }

            mappings.Add(new HslocMapping
            {
                SourceCode = string.IsNullOrWhiteSpace(row.LocationId) ? row.LocalCode : row.LocationId,
                SourceDisplay = string.IsNullOrWhiteSpace(row.LocationName) ? row.LocationAlias : row.LocationName,
                IdentifierSystem = row.LocalCodeSystem,
                IdentifierValue = row.LocalCode,
                HslocCode = row.HSLOCCode
            });
        }

        return mappings;
    }

    public async Task SaveAsync(IReadOnlyList<HslocMapping> mappings, CancellationToken cancellationToken = default)
    {
        var facilityId = _userContext.RequireFacilityId();

        var hslocIdByCode = await BuildHslocIdLookupAsync(cancellationToken);
        var existingByLocalCode = (await SearchAllMappingsAsync(facilityId, cancellationToken))
            .Select(row => (Key: string.IsNullOrWhiteSpace(row.LocationId) ? row.LocalCode : row.LocationId, Row: row))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Key))
            .GroupBy(entry => entry.Key, entry => entry.Row, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var seenLocalCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var mapping in mappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.SourceCode) || string.IsNullOrWhiteSpace(mapping.HslocCode))
            {
                _logger.LogWarning(
                    "Skipping HSLOC mapping for facility {FacilityId}: SourceCode and HslocCode are both required.",
                    facilityId.SanitizeForLog());
                continue;
            }

            if (!hslocIdByCode.TryGetValue(mapping.HslocCode, out var hslocId))
            {
                _logger.LogWarning(
                    "Skipping HSLOC mapping for facility {FacilityId}: HSLOC code {HslocCode} was not found in the reference vocabulary.",
                    facilityId.SanitizeForLog(), mapping.HslocCode.SanitizeForLog());
                continue;
            }

            seenLocalCodes.Add(mapping.SourceCode);

            var localCodeSystem = string.IsNullOrWhiteSpace(mapping.IdentifierSystem) ? LocalCodeSystem : mapping.IdentifierSystem.Trim();
            var localCode = string.IsNullOrWhiteSpace(mapping.IdentifierValue) ? mapping.SourceCode : mapping.IdentifierValue.Trim();

            if (existingByLocalCode.TryGetValue(mapping.SourceCode, out var existingRow))
            {
                if (existingRow.HSLOCId == hslocId
                    && string.Equals(existingRow.LocalCodeSystem, localCodeSystem, StringComparison.Ordinal)
                    && string.Equals(existingRow.LocalCode, localCode, StringComparison.Ordinal))
                {
                    continue;
                }

                var updateResponse = await _normalizationClient.UpdateFacilityLocationLocalCodeMappingAsync(
                    existingRow.Id,
                    new UpdateFacilityLocationLocalCodeMappingRequestApiModel
                    {
                        LocalCodeSystem = localCodeSystem,
                        LocalCode = localCode,
                        HSLOCId = hslocId
                    },
                    cancellationToken);
                LinkResponseHandler.Require(updateResponse, ServiceName, nameof(SaveAsync));
                continue;
            }

            await EnsureFacilityLocationAsync(facilityId, mapping, cancellationToken);

            var createResponse = await _normalizationClient.CreateFacilityLocationLocalCodeMappingAsync(
                facilityId,
                new CreateFacilityLocationLocalCodeMappingRequestApiModel
                {
                    LocationId = mapping.SourceCode,
                    LocalCodeSystem = localCodeSystem,
                    LocalCode = localCode,
                    HSLOCId = hslocId
                },
                cancellationToken);
            LinkResponseHandler.Require(createResponse, ServiceName, nameof(SaveAsync));
        }

        foreach (var stale in existingByLocalCode.Where(entry => !seenLocalCodes.Contains(entry.Key)).Select(entry => entry.Value))
        {
            var deleteResponse = await _normalizationClient.DeleteFacilityLocationLocalCodeMappingAsync(stale.Id, cancellationToken);
            LinkResponseHandler.EnsureSuccess(deleteResponse, ServiceName, nameof(SaveAsync));
        }
    }

    private async Task<List<FacilityLocationLocalCodeMappingApiModel>> SearchAllMappingsAsync(
        string facilityId, CancellationToken cancellationToken)
    {
        var rows = new List<FacilityLocationLocalCodeMappingApiModel>();
        for (var pageNumber = 1; ; pageNumber++)
        {
            var response = await _normalizationClient.SearchFacilityLocationLocalCodeMappingsAsync(
                new SearchFacilityLocationLocalCodeMappingsRequestApiModel
                {
                    FacilityId = facilityId,
                    PageSize = SearchPageSize,
                    PageNumber = pageNumber
                }, cancellationToken);
            var page = LinkResponseHandler.Require(response, ServiceName, nameof(GetAsync));

            rows.AddRange(page.Records);
            if (page.Records.Count < SearchPageSize)
            {
                return rows;
            }
        }
    }

    private async Task<Dictionary<string, Guid>> BuildHslocIdLookupAsync(CancellationToken cancellationToken)
    {
        var response = await _normalizationClient.GetHslocCodesAsync(includeInactive: false, cancellationToken: cancellationToken);
        var codes = LinkResponseHandler.OptionalFromRawBody<List<HslocReferenceCodeJson>>(response, ServiceName, nameof(SaveAsync))
                    ?? [];

        var lookup = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in codes)
        {
            if (string.IsNullOrWhiteSpace(code.HSLOCCode))
            {
                _logger.LogWarning("Skipping HSLOC reference code {Id}: missing required HSLOCCode.", code.Id);
                continue;
            }

            lookup[code.HSLOCCode] = code.Id;
        }

        return lookup;
    }

    private async Task EnsureFacilityLocationAsync(string facilityId, HslocMapping mapping, CancellationToken cancellationToken)
    {
        var existing = await _normalizationClient.GetFacilityLocationAsync(facilityId, mapping.SourceCode, cancellationToken);
        if (existing.StatusCode == StatusCodes.Status404NotFound)
        {
            var createResponse = await _normalizationClient.CreateFacilityLocationAsync(
                facilityId,
                new CreateFacilityLocationRequestApiModel
                {
                    LocationId = mapping.SourceCode,
                    LocationName = mapping.SourceDisplay
                },
                cancellationToken);
            LinkResponseHandler.Require(createResponse, ServiceName, nameof(SaveAsync));
            return;
        }

        LinkResponseHandler.Require(existing, ServiceName, nameof(SaveAsync));
    }
}

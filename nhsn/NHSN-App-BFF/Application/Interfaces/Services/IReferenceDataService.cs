using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;
using LantanaGroup.Link.Shared.Application.Models.Responses;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;

// Reference data shared across every caller. Vendor profiles/timezones are BFF-owned outright —
// no Link call, no facility scope. Encounter codes and HSLOC codes are read live from Terminology
// and Normalization respectively.
public interface IReferenceDataService
{
    IReadOnlyList<VendorProfile> GetVendorProfiles();

    IReadOnlyList<TimezoneResponse> GetTimezones();

    Task<IReadOnlyList<EncounterCode>> GetEncounterCodesAsync(CancellationToken cancellationToken = default);

    // One page of encounter codes, searched and paged by Terminology. `system` is a configured code
    // system label (e.g. "CPT") or url; null combines every configured system into one list (ordered by label, e.g. CPT
    // then SNOMED). A null pageSize uses the shared default (10).
    Task<PagedConfigModel<EncounterCode>> GetEncounterCodePageAsync(
        string? search, string? system, int pageNumber, int? pageSize = null, CancellationToken cancellationToken = default);

    Task<EncounterCodeDetail?> LookupEncounterCodeAsync(string system, string code, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HslocCode>> GetHslocCodesAsync(CancellationToken cancellationToken = default);

    Task<PagedConfigModel<HslocCode>> GetHslocCodesPageAsync(
        string? search, int pageNumber, int? pageSize = null, CancellationToken cancellationToken = default);
}

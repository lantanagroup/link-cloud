using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;

public sealed record FacilityTaskValues
{
    public string? TimeZone { get; init; }
    public EhrVendor? Vendor { get; init; }
    public string? FacilityName { get; init; }
    public bool? ReportingPlanAcknowledged { get; init; }
}

public sealed record ServerTaskValues
{
    public string? FhirServerBaseUrl { get; init; }
    public int? MaxConcurrentRequests { get; init; }
    public int? MaxRetries { get; init; }
    public string? MinAcquisitionPullTime { get; init; }
    public string? MaxAcquisitionPullTime { get; init; }
    public string? LagDuration { get; init; }
    public bool? AuthAcknowledged { get; init; }
}

public sealed record HslocTaskValues
{
    public IReadOnlyList<HslocTaskRow>? Mappings { get; init; }
}

public sealed record HslocTaskRow
{
    public string? SourceCode { get; init; }
    public string? SourceDisplay { get; init; }
    public string? IdentifierSystem { get; init; }
    public string? IdentifierValue { get; init; }
    public string? HslocCode { get; init; }
}

public sealed record EncounterTaskValues
{
    public IReadOnlyList<string>? CodeSystems { get; init; }
    public IReadOnlyList<EncounterTaskRow>? Mappings { get; init; }
}

public sealed record EncounterTaskRow
{
    public string? System { get; init; }
    public string? Code { get; init; }
    public string? Display { get; init; }
    public string? EncounterType { get; init; }
}

public sealed record PoiTaskValues
{
    public IReadOnlyDictionary<string, string?>? PatientListIds { get; init; }
    public string? AcquisitionFrequency { get; init; }
    public EhrVendor? Vendor { get; init; }
    public string? SftpHost { get; init; }
    public int? SftpPort { get; init; }
    public string? SftpRemoteDirectory { get; init; }
    public bool? RemoveFilesAfterProcessing { get; init; }
}

public sealed record IdentityTaskValues
{
    public bool? HasMultipleFacilities { get; init; }
    public string? Method { get; init; }
    public IReadOnlyList<string>? ManagingOrganizationIds { get; init; }
    public IReadOnlyList<LocationTypeEntry>? LocationTypes { get; init; }
    public IReadOnlyList<LocationIdentifierEntry>? LocationIdentifiers { get; init; }
    public string? CustomFhirPath { get; init; }
}

public sealed record MrnTaskValues
{
    public bool? HasMultipleMrn { get; init; }
    public IReadOnlyList<string>? MultipleMrnTypes { get; init; }
    public string? MultipleMrnOtherText { get; init; }
    public IReadOnlyList<string>? UserFacingIdentifierNames { get; init; }
    public bool? IsCalledMrn { get; init; }
    public string? OtherTermUsed { get; init; }
    public bool? CanSearchByIdentifier { get; init; }
    public bool? VariesByFacility { get; init; }
    public IReadOnlyList<string>? VarianceTypes { get; init; }
    public string? VarianceOtherText { get; init; }
    public bool? ChangesOverTime { get; init; }
    public IReadOnlyList<string>? ChangeTypes { get; init; }
    public string? ChangeOtherText { get; init; }
    public IReadOnlyList<MrnIdentifierRuleResponse>? Rules { get; init; }
    public IReadOnlyList<MrnObservationResponse>? Observations { get; init; }
    public MrnSampleSource? SampleSource { get; init; }
}

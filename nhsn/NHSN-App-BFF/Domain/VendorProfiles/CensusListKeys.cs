namespace LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;

// The six census patient-list slots, as the UI names them (its CensusListKey union and
// CENSUS_LIST_KEYS in core/shared/censusConstants.ts). Kept as strings rather than an enum because the wire
// values are hyphenated, which an enum member can't be on .NET 8. A key added here must be added to
// the UI union in the same release; CensusListKeysTests and the UI's poi validate.test.ts hold the
// same list so a one-sided change fails a test.
public static class CensusListKeys
{
    public const string AdmitLt24 = "admit-lt-24";
    public const string Admit24To48 = "admit-24-to-48";
    public const string AdmitGt48 = "admit-gt-48";
    public const string DischargeLt24 = "discharge-lt-24";
    public const string Discharge24To48 = "discharge-24-to-48";
    public const string DischargeGt48 = "discharge-gt-48";

    // Slot order: admit then discharge, each by age band.
    public static readonly IReadOnlyList<string> All =
        [AdmitLt24, Admit24To48, AdmitGt48, DischargeLt24, Discharge24To48, DischargeGt48];
}

using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

// The Organization Identification section has two homes. Data Acquisition owns the method in use
// and its finished rows; DraftJson keeps the facility's working copy of every method's rows, so the
// ones parked under a method that is not in use are still there on the next visit.
public static class LocationOrgDraftMerge
{
    private const string ManagingOrg = "managing-org";
    private const string LocationType = "location-type";
    private const string LocationIdentifier = "location-identifier";
    private const string CustomFhirPath = "custom-fhir-path";

    /// <summary>
    /// The working copy to keep: the section exactly as the facility left it. Unfinished rows are
    /// kept too - they are the facility's work in progress, and only ever block Continue on the
    /// method they belong to.
    /// </summary>
    public static LocationOrgWorkflowState ToWorkflowState(LocationOrgSection? section) => new()
    {
        Method = section?.Method,

        // Coalesced: a request body that names a list with a JSON null deserializes to a real null,
        // past the property's own default.
        ManagingOrganizationIds = (section?.ManagingOrganizationIds ?? []).ToList(),
        LocationTypes = (section?.LocationTypes ?? []).ToList(),
        LocationIdentifiers = (section?.LocationIdentifiers ?? []).ToList(),
        CustomFhirPath = section?.CustomFhirPath
    };

    /// <summary>
    /// What the step shows. Data Acquisition's answer wins for the method it reports, since that is
    /// what Link actually resolves locations with and it can be changed outside onboarding. Every
    /// other method's rows come from the working copy. With nothing from Data Acquisition - no
    /// configuration saved yet, or it could not be read - the working copy is shown whole.
    /// </summary>
    public static LocationOrgSection Merge(LocationOrgSection? fromDataAcquisition, LocationOrgWorkflowState? stored)
    {
        stored ??= new LocationOrgWorkflowState();
        var active = fromDataAcquisition?.Method;

        return new LocationOrgSection
        {
            Method = active ?? stored.Method,
            ManagingOrganizationIds = active == ManagingOrg
                ? fromDataAcquisition!.ManagingOrganizationIds ?? []
                : stored.ManagingOrganizationIds ?? [],
            LocationTypes = active == LocationType
                ? fromDataAcquisition!.LocationTypes ?? []
                : stored.LocationTypes ?? [],
            LocationIdentifiers = active == LocationIdentifier
                ? fromDataAcquisition!.LocationIdentifiers ?? []
                : stored.LocationIdentifiers ?? [],
            CustomFhirPath = active == CustomFhirPath
                ? fromDataAcquisition!.CustomFhirPath
                : stored.CustomFhirPath
        };
    }
}

namespace LantanaGroup.Link.Shared.Application.Models.Configs;

/// <summary>
/// Limits on the FHIR servers a facility user can point Link at. See dev-docs/fhir-connection-test.md.
/// </summary>
public class FhirServerConnectionSettings
{
    public const string SectionName = "FhirServerConnection";

    /// <summary>
    /// Permits hosts on internal addresses. Only for local and test stacks, never a production one.
    /// </summary>
    public bool AllowInternalAddresses { get; set; }
}

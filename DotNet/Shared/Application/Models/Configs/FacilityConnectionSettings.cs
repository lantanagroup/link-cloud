namespace LantanaGroup.Link.Shared.Application.Models.Configs;

/// <summary>
/// Limits on the servers a facility user can have Link connect to. See dev-docs/facility-connection-tests.md.
/// </summary>
public class FacilityConnectionSettings
{
    public const string SectionName = "FacilityConnection";

    /// <summary>
    /// Permits hosts on private and loopback addresses. Only for local and test stacks, never a production one.
    /// </summary>
    public bool AllowInternalAddresses { get; set; }
}

namespace LantanaGroup.Link.Nhsn.App.Bff.Settings;

// Auto-enrolling a facility in the ACH Monthly reporting plan during onboarding: on the
// reporting-plan step save when Tenant already holds the facility, otherwise on the facility-info
// step save that creates it. Off by default -- independent of QueryPlanAutoSeedSettings, since
// these are separate capabilities each worth toggling on its own in lower environments before
// production.
public class MeasureReportingAutoEnrollSettings
{
    public const string SectionName = "MeasureReportingAutoEnroll";

    public bool Enabled { get; set; } = false;
}

using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Facility Details: Tenant's time zone, and the reporting-plan acknowledgement, which stays in the
// BFF. The EHR vendor and the facility name are the facility's, set through PUT /onboarding/vendor
// and PUT /onboarding/facility-name; OnboardingTaskService puts them into these values on every save
// so Tenant gets them when the task completes.
public sealed class FacilityTaskHandler : OnboardingTaskHandler<FacilityTaskValues>
{

    private readonly IFacilityGateway _facilityGateway;
    private readonly IReferenceDataService _referenceDataService;
    private readonly INhsnUserContext _userContext;

    public FacilityTaskHandler(
        IFacilityGateway facilityGateway,
        IReferenceDataService referenceDataService,
        INhsnUserContext userContext)
    {
        _facilityGateway = facilityGateway;
        _referenceDataService = referenceDataService;
        _userContext = userContext;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Facility;

    protected override void Validate(FacilityTaskValues values, TaskValidation validation)
    {
        var timeZone = validation.RequireText(NhsnAppConstants.Facility.TimeZone, values.TimeZone);
        if (timeZone is not null && !_referenceDataService.GetTimezones().Any(zone => zone.Id == timeZone))
        {
            validation.AddError(NhsnAppConstants.Facility.TimeZone, OnboardingTaskErrorCodes.InvalidOption);
        }

        // The vendor is always filled in by the service; a facility without one can't save this task.
        // Approving the reporting plan is not required: it can be done later, before onboarding finishes.
        if (values.Vendor is null)
        {
            validation.MarkMissing();
        }
    }

    // The vendor is left out: a change to it is the vendor endpoint's, which writes Tenant and resets
    // what depends on it. Hashing it here would make the next Facility save repeat those resets.
    protected override object Canonicalize(FacilityTaskValues values) => new
    {
        timeZone = Trimmed(values.TimeZone)
    };

    protected override async Task<FacilityTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var facility = await _facilityGateway.GetAsync(facilityId, cancellationToken);
        return new FacilityTaskValues { TimeZone = facility?.TimeZone, Vendor = facility?.Vendor };
    }

    protected override Task WriteValuesToLinkAsync(string facilityId, FacilityTaskValues values, CancellationToken cancellationToken) =>
        _facilityGateway.SaveAsync(new FacilityInfo
        {
            FacilityId = facilityId,
            // The renamed name when there is one (the service fills it in), else the token's.
            FacilityName = values.FacilityName ?? _userContext.FacilityName,
            NhsnOrgId = NhsnOrgIdClaim.ToNhsnOrgId(facilityId),
            TimeZone = Trimmed(values.TimeZone),
            Vendor = values.Vendor
        }, cancellationToken);

    protected override FacilityTaskValues OverlayWorkflowFields(FacilityTaskValues values, OnboardingTaskWorkflow workflow) =>
        values with { ReportingPlanAcknowledged = workflow.ReportingPlanAcknowledged };

    protected override OnboardingTaskWorkflow CaptureWorkflowFields(FacilityTaskValues values, OnboardingTaskWorkflow workflow) =>
        workflow with { ReportingPlanAcknowledged = values.ReportingPlanAcknowledged };
}

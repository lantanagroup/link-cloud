using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

// The automated form of the manual seeding steps in generate-test-report-seeding.md (measure
// definition, measure mapping, enrollment, query plan). Each part is behind its own flag and is
// find-then-create, so repeating it on every Facility Details save is safe.
//
// A facility that already has an operational query plan is left alone: it may be hand-configured,
// and nothing here is allowed to overwrite it.
public sealed class FacilityProvisioningService : IFacilityProvisioningService
{
    private readonly IReportingPlanGateway _reportingPlanGateway;
    private readonly IDataAcquisitionGateway _dataAcquisitionGateway;
    private readonly IQueryPlanTemplateProvider _queryPlanTemplateProvider;
    private readonly MeasureReportingAutoEnrollSettings _autoEnrollSettings;
    private readonly QueryPlanAutoSeedSettings _queryPlanSettings;
    private readonly ILogger<FacilityProvisioningService> _logger;

    public FacilityProvisioningService(
        IReportingPlanGateway reportingPlanGateway,
        IDataAcquisitionGateway dataAcquisitionGateway,
        IQueryPlanTemplateProvider queryPlanTemplateProvider,
        IOptions<MeasureReportingAutoEnrollSettings> autoEnrollSettings,
        IOptions<QueryPlanAutoSeedSettings> queryPlanSettings,
        ILogger<FacilityProvisioningService> logger)
    {
        _reportingPlanGateway = reportingPlanGateway;
        _dataAcquisitionGateway = dataAcquisitionGateway;
        _queryPlanTemplateProvider = queryPlanTemplateProvider;
        _autoEnrollSettings = autoEnrollSettings.Value;
        _queryPlanSettings = queryPlanSettings.Value;
        _logger = logger;
    }

    public async Task ProvisionAsync(string facilityId, EhrVendor? vendor, CancellationToken cancellationToken = default)
    {
        if (_autoEnrollSettings.Enabled)
        {
            await RunAsync(facilityId, NhsnAppConstants.MeasureEnrollmentStep,
                () => _reportingPlanGateway.EnsureFacilityEnrolledInMeasureAsync(facilityId, cancellationToken));
        }

        if (_queryPlanSettings.Enabled && vendor is not null)
        {
            await RunAsync(facilityId, NhsnAppConstants.QueryPlanSeedStep, () => EnsureQueryPlanAsync(facilityId, vendor.Value, cancellationToken));
        }
    }

    private async Task<bool> EnsureQueryPlanAsync(string facilityId, EhrVendor vendor, CancellationToken cancellationToken)
    {
        if (await _dataAcquisitionGateway.GetQueryPlanAsync(facilityId, NhsnAppConstants.OperationalQueryPlanType, cancellationToken) is not null)
        {
            return false;
        }

        var template = await _queryPlanTemplateProvider.GetTemplateAsync(vendor, cancellationToken);
        if (template is null)
        {
            return false;
        }

        template.FacilityId = facilityId;
        return await _dataAcquisitionGateway.CreateQueryPlanAsync(facilityId, template, cancellationToken);
    }

    // A downstream outage must not fail the facility save, so the failure is logged and swallowed.
    private async Task RunAsync(string facilityId, string part, Func<Task<bool>> action)
    {
        try
        {
            var changed = await action();
            _logger.LogInformation("Facility {FacilityId} {Part}: {Outcome}.", facilityId, part, changed ? "created" : "already in place");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Facility {FacilityId} {Part} failed; it is retried on the next Facility Details save.", facilityId, part);
        }
    }
}

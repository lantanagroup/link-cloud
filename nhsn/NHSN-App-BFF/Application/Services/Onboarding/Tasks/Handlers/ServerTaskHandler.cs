using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using System.Xml;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.FacilityAdministration;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Set Up Server Connection: Data Acquisition's FHIR configuration and Query Dispatch's lag, written
// through FacilityAdministrationService exactly as Phase 1's fhir step does. The IT-authentication
// tick stays in the BFF. Completion also needs a passing connection test for these exact values,
// which OnboardingTaskEvidence checks, not this handler.
public sealed class ServerTaskHandler : OnboardingTaskHandler<ServerTaskValues>
{

    // Long enough for any real base URL; the general text cap is too short for one with a path.
    private const int MaxUrlLength = 2048;

    private readonly IFacilityAdministrationService _facilityAdministrationService;
    private readonly IFhirConfigurationGateway _fhirGateway;
    private readonly IQueryDispatchGateway _queryDispatchGateway;

    public ServerTaskHandler(
        IFacilityAdministrationService facilityAdministrationService,
        IFhirConfigurationGateway fhirGateway,
        IQueryDispatchGateway queryDispatchGateway)
    {
        _facilityAdministrationService = facilityAdministrationService;
        _fhirGateway = fhirGateway;
        _queryDispatchGateway = queryDispatchGateway;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Server;

    protected override void Validate(ServerTaskValues values, TaskValidation validation)
    {
        var url = validation.RequireText(NhsnAppConstants.Server.Url, values.FhirServerBaseUrl, MaxUrlLength);
        if (url is not null && !FieldValidationRules.IsValidFhirServerUrl(url))
        {
            validation.AddError(NhsnAppConstants.Server.Url, OnboardingTaskErrorCodes.InvalidUrl);
        }

        CheckRange(validation, NhsnAppConstants.Server.MaxConcurrentRequests, values.MaxConcurrentRequests,
            FieldValidationRules.MaxConcurrentRequestsMin, FieldValidationRules.MaxConcurrentRequestsCap, required: true);
        // Optional, as on the screen: left empty, Link is given no retries (Phase 1's fhir step did the same).
        CheckRange(validation, NhsnAppConstants.Server.MaxRetries, values.MaxRetries,
            FieldValidationRules.MaxRetriesMin, FieldValidationRules.MaxRetriesCap, required: false);

        ValidatePullWindow(values, validation);

        var lag = Trimmed(values.LagDuration);
        if (lag is not null)
        {
            var parsed = FieldValidationRules.ParseIsoDuration(lag);
            if (parsed is null)
            {
                validation.AddError(NhsnAppConstants.Server.LagDuration, OnboardingTaskErrorCodes.InvalidDuration);
            }
            else if (!FieldValidationRules.IsValidLagDuration(parsed.Value))
            {
                validation.AddError(NhsnAppConstants.Server.LagDuration, OnboardingTaskErrorCodes.OutOfRange);
            }
        }

        if (values.AuthAcknowledged != true)
        {
            validation.MarkMissing();
        }
    }

    protected override object Canonicalize(ServerTaskValues values) => new
    {
        fhirServerBaseUrl = Trimmed(values.FhirServerBaseUrl),
        maxConcurrentRequests = values.MaxConcurrentRequests,
        // Hashed as written to Link (an empty value is sent as 0), so a Complete task read back from
        // Link hashes the same as the values that were saved.
        maxRetries = values.MaxRetries ?? 0,
        minAcquisitionPullTime = Trimmed(values.MinAcquisitionPullTime),
        maxAcquisitionPullTime = Trimmed(values.MaxAcquisitionPullTime),

        // P1D and PT24H are the same lag, so the hash compares the duration, not its spelling. An
        // empty lag is written as zero, so it hashes as zero too.
        lagDuration = Trimmed(values.LagDuration) switch
        {
            null => XmlConvert.ToString(TimeSpan.Zero),
            var lag => FieldValidationRules.ParseIsoDuration(lag) is { } parsed ? XmlConvert.ToString(parsed) : lag
        }
    };

    protected override async Task<ServerTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var fhir = await _fhirGateway.GetAsync(facilityId, cancellationToken);
        var lag = await _queryDispatchGateway.GetLagDurationAsync(facilityId, cancellationToken);

        return new ServerTaskValues
        {
            FhirServerBaseUrl = fhir?.FhirServerBaseUrl,
            MaxConcurrentRequests = fhir?.MaxConcurrentRequests,
            MaxRetries = fhir?.MaxRetries,
            MinAcquisitionPullTime = fhir?.MinAcquisitionPullTime,
            MaxAcquisitionPullTime = fhir?.MaxAcquisitionPullTime,
            LagDuration = lag
        };
    }

    protected override async Task WriteValuesToLinkAsync(string facilityId, ServerTaskValues values, CancellationToken cancellationToken)
    {
        var lag = Trimmed(values.LagDuration) is { } text ? FieldValidationRules.ParseIsoDuration(text) ?? TimeSpan.Zero : TimeSpan.Zero;

        var written = await _facilityAdministrationService.UpdateFhirServerInfoAsync(facilityId, new UpdateFhirServerInfoRequest
        {
            // Validate has already required these; a complete save never reaches here without them.
            FhirServerBaseUrl = Trimmed(values.FhirServerBaseUrl)!,
            MaxConcurrentRequests = values.MaxConcurrentRequests!.Value,
            MaxRetries = values.MaxRetries ?? 0,
            MinAcquisitionPullTime = Trimmed(values.MinAcquisitionPullTime) ?? string.Empty,
            MaxAcquisitionPullTime = Trimmed(values.MaxAcquisitionPullTime) ?? string.Empty,
            LagDays = lag.Days,
            LagHours = lag.Hours,
            LagMinutes = lag.Minutes
        }, cancellationToken);

        // Data Acquisition takes the facility's time zone from Tenant. Facility Details is a
        // prerequisite of this task, so a missing Tenant record means it was removed out of band.
        if (written is null)
        {
            throw new OnboardingTaskStateException(facilityId, Key, OnboardingTaskErrorCodes.FacilityNotRegistered,
                OnboardingTaskStateDetails.FacilityNotRegistered);
        }
    }

    protected override ServerTaskValues OverlayWorkflowFields(ServerTaskValues values, OnboardingTaskWorkflow workflow) =>
        values with { AuthAcknowledged = workflow.AuthAcknowledged };

    protected override OnboardingTaskWorkflow CaptureWorkflowFields(ServerTaskValues values, OnboardingTaskWorkflow workflow) =>
        workflow with { AuthAcknowledged = values.AuthAcknowledged };

    private static void CheckRange(TaskValidation validation, string field, int? value, int min, int max, bool required)
    {
        if (value is null)
        {
            if (required)
            {
                validation.MarkMissing();
            }
        }
        else if (!FieldValidationRules.IsIntInRange(value.Value, min, max))
        {
            validation.AddError(field, OnboardingTaskErrorCodes.OutOfRange);
        }
    }

    // Optional as a pair. Only one of the two set is a window Data Acquisition never matches, but
    // while the user is typing it is just unfinished, so it keeps the task Incomplete rather than
    // refusing the save.
    private static void ValidatePullWindow(ServerTaskValues values, TaskValidation validation)
    {
        var min = Trimmed(values.MinAcquisitionPullTime);
        var max = Trimmed(values.MaxAcquisitionPullTime);

        if (min is not null && !FieldValidationRules.IsPullTime(min))
        {
            validation.AddError(NhsnAppConstants.Server.MinPullTime, OnboardingTaskErrorCodes.InvalidTime);
        }

        if (max is not null && !FieldValidationRules.IsPullTime(max))
        {
            validation.AddError(NhsnAppConstants.Server.MaxPullTime, OnboardingTaskErrorCodes.InvalidTime);
        }

        if ((min is null) != (max is null))
        {
            validation.MarkMissing();
        }
        else if (min is not null && max is not null &&
                 FieldValidationRules.IsPullTime(min) && FieldValidationRules.IsPullTime(max) &&
                 !FieldValidationRules.IsPullTimeOrderValid(min, max))
        {
            validation.AddError(NhsnAppConstants.Server.MaxPullTime, OnboardingTaskErrorCodes.PullTimeOrder);
        }
    }
}

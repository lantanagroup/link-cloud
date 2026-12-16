using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

// The facility's EHR vendor and display name: settings of the facility, not of a task, so changing
// them from any screen's header never touches a task row's RowVersion. Each runs under the facility
// write lock, and every Link read happens before the Tenant write, which is last before the commit:
// anything that throws leaves every row as it was.
//
// Hazards handled here rather than in the static rules:
// - Tenant has the facility's record only once Facility Details is complete. Before that, Facility
//   Details sends the vendor and name when it completes; after it, they are written to Tenant at
//   once, sending only the changed value so the others Tenant holds are kept.
// - A Tenant facility save can withdraw the measure enrollment and query plan, so every Tenant write
//   here provisions again.
// - A vendor switch invalidates what was checked against the old vendor (OnboardingTaskGraph
//   .TasksToResetForVendorChange); the first choice resets nothing, as nothing was checked yet.
public sealed class FacilitySettingsService : IFacilitySettingsService
{
    private readonly OnboardingTaskStore _store;
    private readonly OnboardingResetEffects _resetEffects;
    private readonly INhsnUserContext _userContext;
    private readonly IFacilityWriteLock _writeLock;
    private readonly IFacilityGateway _facilityGateway;
    private readonly IFacilityProvisioningService _provisioningService;
    private readonly ILogger<FacilitySettingsService> _logger;

    public FacilitySettingsService(
        OnboardingTaskStore store,
        OnboardingResetEffects resetEffects,
        INhsnUserContext userContext,
        IFacilityWriteLock writeLock,
        IFacilityGateway facilityGateway,
        IFacilityProvisioningService provisioningService,
        ILogger<FacilitySettingsService> logger)
    {
        _store = store;
        _resetEffects = resetEffects;
        _userContext = userContext;
        _writeLock = writeLock;
        _facilityGateway = facilityGateway;
        _provisioningService = provisioningService;
        _logger = logger;
    }

    public async Task<OnboardingTasksResponse> SelectVendorAsync(EhrVendor vendor, CancellationToken cancellationToken = default)
    {
        var facilityId = _store.RequireFacilityAdmin();

        TaskValidation.ThrowInvalidOptionException(OnboardingTaskKey.Facility, OnboardingTaskErrorCodes.VendorField, vendor);

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await _store.LoadFacilityForWriteAsync(facilityId, cancellationToken);
        var previousVendor = facility.Vendor;
        if (previousVendor == vendor)
        {
            return new OnboardingTasksResponse { Tasks = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true) };
        }

        var complete = OnboardingTaskGraph.CompleteTasks(rows);
        var resetTasks = previousVendor is null
            ? []
            : OnboardingTaskGraph.TasksToResetForVendorChange(
                complete,
                complete.Contains(OnboardingTaskKey.Mrn) && await _resetEffects.MrnSamplesFromCensusAsync(cancellationToken));

        var now = DateTime.UtcNow;
        facility.Vendor = vendor;
        OnboardingTaskSave.ResetForVendorChange(rows, resetTasks, _userContext.ExternalUserId, now);
        await _resetEffects.StageAsync(facilityId, resetTasks, now, cancellationToken);
        _store.MarkStarted(facility, now);

        if (complete.Contains(OnboardingTaskKey.Facility))
        {
            await _facilityGateway.SaveAsync(new FacilityInfo { FacilityId = facilityId, Vendor = vendor }, cancellationToken);
            await _provisioningService.ProvisionAsync(facilityId, vendor, cancellationToken);
        }

        await _store.SaveChangesAsync(facilityId, OnboardingTaskKey.Facility, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation(
            "Selected EHR vendor {Vendor} for facility {FacilityId}: Previous={PreviousVendor}; Reset={ResetTasks}.",
            vendor, facilityId, previousVendor?.ToString() ?? "none", string.Join(",", resetTasks));

        return new OnboardingTasksResponse { Tasks = OnboardingTaskGraph.DeriveStatus(rows, vendorSelected: true) };
    }

    // An invalid name is refused with 422 before the lock is taken; the UI checks the same rule, so
    // this is the backstop. The name itself is user-entered text, so it is not logged.
    public async Task RenameFacilityAsync(string? facilityName, CancellationToken cancellationToken = default)
    {
        var facilityId = _store.RequireFacilityAdmin();

        var name = facilityName?.Trim() ?? string.Empty;
        var error = name.Length == 0 || !FieldValidationRules.IsSafeDisplayText(name) ? OnboardingTaskErrorCodes.InvalidFormat
            : name.Length > FieldValidationRules.FacilityNameMaxLength ? OnboardingTaskErrorCodes.TooLong
            : null;
        if (error is not null)
        {
            throw new OnboardingTaskValidationException(OnboardingTaskKey.Facility,
                new Dictionary<string, string[]> { [NhsnAppConstants.Facility.FacilityName] = [error] });
        }

        await using var writeLock = await _writeLock.AcquireAsync(facilityId, cancellationToken);

        var (facility, rows) = await _store.LoadFacilityForWriteAsync(facilityId, cancellationToken);
        if (name == (facility.FacilityName ?? _userContext.FacilityName))
        {
            return;
        }

        facility.FacilityName = name;
        _store.StampModified(facility, DateTime.UtcNow);

        if (OnboardingTaskGraph.CompleteTasks(rows).Contains(OnboardingTaskKey.Facility))
        {
            await _facilityGateway.SaveAsync(new FacilityInfo { FacilityId = facilityId, FacilityName = name }, cancellationToken);
            await _provisioningService.ProvisionAsync(facilityId, facility.Vendor, cancellationToken);
        }

        await _store.SaveChangesAsync(facilityId, OnboardingTaskKey.Facility, cancellationToken);
        await writeLock.CommitAsync(cancellationToken);

        _logger.LogInformation("Renamed facility {FacilityId}.", facilityId);
    }
}

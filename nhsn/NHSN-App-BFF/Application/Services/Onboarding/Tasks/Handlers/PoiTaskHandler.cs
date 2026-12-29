using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Configure Patient of Interest List: Epic's six FHIR List ids (Data Acquisition) and the acquisition
// frequency (Census). Completion also needs a census pull that found all six lists for these exact
// ids and a reviewer's "results are valid", which OnboardingTaskEvidence checks.
//
// Only the Epic patient-list method is covered: v4 has no Cerner sFTP task.
public sealed class PoiTaskHandler : OnboardingTaskHandler<PoiTaskValues>
{

    private readonly IPatientListGateway _patientListGateway;
    private readonly ICensusConfigurationGateway _censusGateway;
    private readonly ICensusSnapshotService _censusSnapshots;

    public PoiTaskHandler(IPatientListGateway patientListGateway, ICensusConfigurationGateway censusGateway, ICensusSnapshotService censusSnapshots)
    {
        _patientListGateway = patientListGateway;
        _censusGateway = censusGateway;
        _censusSnapshots = censusSnapshots;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Poi;

    // The six list slots, in the order the UI shows them.
    public static IReadOnlyList<string> ListKeys { get; } = VendorProfileCatalog.Find(EhrVendor.Epic)?.PatientListKeys ?? [];

    // The six ids, trimmed, when every one is present - what a census pull needs. Null otherwise.
    public static IReadOnlyDictionary<string, string>? CompleteListIds(PoiTaskValues values)
    {
        var ids = ListKeys.ToDictionary(key => key, key => Trimmed(values.PatientListIds?.GetValueOrDefault(key)), StringComparer.Ordinal);
        return ids.Values.Any(id => id is null)
            ? null
            : ids.ToDictionary(pair => pair.Key, pair => pair.Value!, StringComparer.Ordinal);
    }

    protected override void Validate(PoiTaskValues values, TaskValidation validation)
    {
        var ids = values.PatientListIds ?? new Dictionary<string, string?>();

        foreach (var key in ids.Keys.Where(key => !ListKeys.Contains(key, StringComparer.Ordinal)))
        {
            validation.AddError($"{NhsnAppConstants.Poi.PatientListIds}.{key}", OnboardingTaskErrorCodes.InvalidOption);
        }

        foreach (var key in ListKeys)
        {
            var field = $"{NhsnAppConstants.Poi.PatientListIds}.{key}";
            var id = validation.OptionalText(field, ids.GetValueOrDefault(key), FieldValidationRules.MaxFhirIdLength);
            if (id is null)
            {
                validation.MarkMissing();
            }
            else if (id.Length <= FieldValidationRules.MaxFhirIdLength && !FieldValidationRules.IsFhirId(id))
            {
                validation.AddError(field, OnboardingTaskErrorCodes.InvalidFhirId);
            }
        }

        FlagDuplicateRows(ListKeys, key => Trimmed(ids.GetValueOrDefault(key)),
            index => $"{NhsnAppConstants.Poi.PatientListIds}.{ListKeys[index]}", validation);

        var frequency = validation.RequireText(NhsnAppConstants.Poi.AcquisitionFrequency, values.AcquisitionFrequency);
        if (frequency is not null)
        {
            var minutes = FieldValidationRules.CensusFrequencyMinutes(frequency);
            if (minutes is null)
            {
                validation.AddError(NhsnAppConstants.Poi.AcquisitionFrequency, OnboardingTaskErrorCodes.InvalidDuration);
            }
            else if (!FieldValidationRules.IsIntInRange(minutes.Value,
                         FieldValidationRules.CensusFrequencyMinMinutes, FieldValidationRules.CensusFrequencyMaxMinutes))
            {
                validation.AddError(NhsnAppConstants.Poi.AcquisitionFrequency, OnboardingTaskErrorCodes.OutOfRange);
            }
        }
    }

    // In slot order, so the same ids in the same slots always hash the same. The frequency compares
    // as minutes, so PT1H0M and PT0H60M are the same value.
    protected override object Canonicalize(PoiTaskValues values) => new
    {
        patientListIds = ListKeys.Select(key => new { key, id = Trimmed(values.PatientListIds?.GetValueOrDefault(key)) }).ToList(),
        acquisitionFrequencyMinutes = Trimmed(values.AcquisitionFrequency) is { } frequency
            ? FieldValidationRules.CensusFrequencyMinutes(frequency)
            : null
    };

    protected override async Task<PoiTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var ids = await _patientListGateway.GetConfigurationAsync(facilityId, cancellationToken);
        var frequency = await _censusGateway.GetAcquisitionFrequencyAsync(facilityId, cancellationToken);

        return new PoiTaskValues
        {
            PatientListIds = ids.ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.Ordinal),
            AcquisitionFrequency = frequency
        };
    }

    protected override async Task WriteValuesToLinkAsync(string facilityId, PoiTaskValues values, CancellationToken cancellationToken)
    {
        await _censusGateway.SaveAcquisitionFrequencyAsync(facilityId, values.AcquisitionFrequency!.Trim(), cancellationToken);
        await _patientListGateway.SaveConfigurationAsync(facilityId, CompleteListIds(values)!, cancellationToken);
        _censusSnapshots.Evict(facilityId);
    }
}

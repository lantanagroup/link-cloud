using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.VendorProfiles;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Configure Patient of Interest List, in the facility's census method. Epic: six FHIR List ids (Data
// Acquisition) and the acquisition frequency (Census). Cerner: the SFTP location of the census
// extract files (Data Acquisition) and the frequency. Which one applies is the facility's vendor,
// which OnboardingTaskService puts into Vendor on every evaluation; a facility with no vendor yet is
// treated as Epic. Epic completion also needs a census pull and a reviewer's "results are valid",
// which OnboardingTaskEvidence checks. SFTP credentials are not part of these values: they are
// write-only and never stored here.
public sealed class PoiTaskHandler : OnboardingTaskHandler<PoiTaskValues>
{

    private readonly IPatientListGateway _patientListGateway;
    private readonly ISftpConfigurationGateway _sftpGateway;
    private readonly ICensusConfigurationGateway _censusGateway;
    private readonly ICensusSnapshotService _censusSnapshots;
    private readonly IFacilityGateway _facilityGateway;

    public PoiTaskHandler(
        IPatientListGateway patientListGateway,
        ISftpConfigurationGateway sftpGateway,
        ICensusConfigurationGateway censusGateway,
        ICensusSnapshotService censusSnapshots,
        IFacilityGateway facilityGateway)
    {
        _patientListGateway = patientListGateway;
        _sftpGateway = sftpGateway;
        _censusGateway = censusGateway;
        _censusSnapshots = censusSnapshots;
        _facilityGateway = facilityGateway;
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

    private static bool IsCerner(PoiTaskValues values) => values.Vendor == EhrVendor.Cerner;

    protected override void Validate(PoiTaskValues values, TaskValidation validation)
    {
        if (IsCerner(values))
        {
            ValidateSftpLocation(values, validation);
        }
        else
        {
            ValidatePatientLists(values, validation);
        }

        ValidateFrequency(values, validation);
    }

    private static void ValidateSftpLocation(PoiTaskValues values, TaskValidation validation)
    {
        var host = validation.RequireText(NhsnAppConstants.Poi.SftpHost, values.SftpHost);
        if (host is not null && host.Length <= FieldValidationRules.MaxTaskTextLength && !FieldValidationRules.IsValidSftpHost(host))
        {
            validation.AddError(NhsnAppConstants.Poi.SftpHost, OnboardingTaskErrorCodes.InvalidFormat);
        }

        if (values.SftpPort is not { } port)
        {
            validation.MarkMissing();
        }
        else if (!FieldValidationRules.IsIntInRange(port, FieldValidationRules.SftpPortMin, FieldValidationRules.SftpPortMax))
        {
            validation.AddError(NhsnAppConstants.Poi.SftpPort, OnboardingTaskErrorCodes.OutOfRange);
        }

        var directory = validation.OptionalText(NhsnAppConstants.Poi.SftpRemoteDirectory, values.SftpRemoteDirectory);
        if (directory is not null && directory.Length <= FieldValidationRules.MaxTaskTextLength &&
            !FieldValidationRules.IsValidSftpRemoteDirectory(directory))
        {
            validation.AddError(NhsnAppConstants.Poi.SftpRemoteDirectory, OnboardingTaskErrorCodes.InvalidFormat);
        }
    }

    private static void ValidatePatientLists(PoiTaskValues values, TaskValidation validation)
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
    }

    private static void ValidateFrequency(PoiTaskValues values, TaskValidation validation)
    {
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
    // For Cerner the host compares ignoring case, and a blank directory or an unset remove-files
    // choice counts as its default, so the same configuration always hashes the same.
    protected override object Canonicalize(PoiTaskValues values)
    {
        var frequencyMinutes = Trimmed(values.AcquisitionFrequency) is { } frequency
            ? FieldValidationRules.CensusFrequencyMinutes(frequency)
            : null;

        return IsCerner(values)
            ? new
            {
                sftpHost = Trimmed(values.SftpHost)?.ToLowerInvariant(),
                sftpPort = values.SftpPort,
                sftpRemoteDirectory = RemoteDirectory(values),
                removeFilesAfterProcessing = RemoveFiles(values),
                acquisitionFrequencyMinutes = frequencyMinutes
            }
            : (object)new
            {
                patientListIds = ListKeys.Select(key => new { key, id = Trimmed(values.PatientListIds?.GetValueOrDefault(key)) }).ToList(),
                acquisitionFrequencyMinutes = frequencyMinutes
            };
    }

    protected override async Task<PoiTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var vendor = (await _facilityGateway.GetAsync(facilityId, cancellationToken))?.Vendor;
        var frequency = await _censusGateway.GetAcquisitionFrequencyAsync(facilityId, cancellationToken);

        if (vendor == EhrVendor.Cerner)
        {
            var sftp = await _sftpGateway.GetConfigurationAsync(facilityId, cancellationToken);
            return new PoiTaskValues
            {
                Vendor = vendor,
                SftpHost = sftp?.Host,
                SftpPort = sftp?.Port,
                SftpRemoteDirectory = sftp?.RemoteDirectory,
                RemoveFilesAfterProcessing = sftp?.RemoveAfterProcessing,
                AcquisitionFrequency = frequency
            };
        }

        var ids = await _patientListGateway.GetConfigurationAsync(facilityId, cancellationToken);
        return new PoiTaskValues
        {
            Vendor = vendor,
            PatientListIds = ids.ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.Ordinal),
            AcquisitionFrequency = frequency
        };
    }

    protected override async Task WriteValuesToLinkAsync(string facilityId, PoiTaskValues values, CancellationToken cancellationToken)
    {
        await _censusGateway.SaveAcquisitionFrequencyAsync(facilityId, values.AcquisitionFrequency!.Trim(), cancellationToken);

        if (IsCerner(values))
        {
            await SaveSftpLocationAsync(facilityId, values, credentials: null, cancellationToken);
            return;
        }

        await _patientListGateway.SaveConfigurationAsync(facilityId, CompleteListIds(values)!, cancellationToken);
        _censusSnapshots.Evict(facilityId);
    }

    // Saves the Cerner SFTP location, and the credentials when there are any, replacing a leftover FHIR
    // list configuration. The credentials go last because Data Acquisition refuses them until the
    // configuration exists, and they are passed straight through: never stored, logged or returned.
    public async Task SaveSftpLocationAsync(
        string facilityId,
        PoiTaskValues values,
        SftpCredentialsRequest? credentials,
        CancellationToken cancellationToken)
    {
        await _patientListGateway.DeleteConfigurationIfExistsAsync(facilityId, cancellationToken);
        await _sftpGateway.SaveConfigurationAsync(facilityId, new SftpConfig
        {
            Host = values.SftpHost!.Trim(),
            Port = values.SftpPort!.Value,
            RemoteDirectory = RemoteDirectory(values),
            RemoveAfterProcessing = RemoveFiles(values)
        }, cancellationToken);

        if (credentials is not null)
        {
            await _sftpGateway.SaveCredentialsAsync(facilityId, credentials.Username, credentials.Password, cancellationToken);
        }
    }

    private static string RemoteDirectory(PoiTaskValues values) =>
        Trimmed(values.SftpRemoteDirectory) ?? NhsnAppConstants.Poi.RootRemoteDirectory;

    private static bool RemoveFiles(PoiTaskValues values) =>
        values.RemoveFilesAfterProcessing ?? NhsnAppConstants.Poi.DefaultRemoveFilesAfterProcessing;
}

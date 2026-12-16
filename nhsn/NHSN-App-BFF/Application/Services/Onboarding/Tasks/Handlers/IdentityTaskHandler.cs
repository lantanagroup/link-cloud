using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Confirm Facility's Identity: whether the FHIR server serves more than one facility (BFF-held) and,
// when it does, the Organization Identification rule Data Acquisition uses to tell this facility's
// data apart - written through the same gateway as Phase 1's location-org step.
//
// "No" completes the task with nothing to write: there is no rule to configure. An earlier "Yes"
// rule stays in Data Acquisition, because the gateway has no delete.
public sealed class IdentityTaskHandler : OnboardingTaskHandler<IdentityTaskValues>
{
    public const string ManagingOrgMethod = "managing-org";
    public const string LocationTypeMethod = "location-type";
    public const string LocationIdentifierMethod = "location-identifier";
    public const string CustomFhirPathMethod = "custom-fhir-path";


    private static readonly string[] Methods = [ManagingOrgMethod, LocationTypeMethod, LocationIdentifierMethod, CustomFhirPathMethod];

    private readonly IOrganizationLocationConfigurationGateway _organizationLocationGateway;
    private readonly ILogger<IdentityTaskHandler> _logger;

    public IdentityTaskHandler(IOrganizationLocationConfigurationGateway organizationLocationGateway, ILogger<IdentityTaskHandler> logger)
    {
        _organizationLocationGateway = organizationLocationGateway;
        _logger = logger;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Identity;

    protected override void Validate(IdentityTaskValues values, TaskValidation validation)
    {
        if (values.HasMultipleFacilities is null)
        {
            validation.MarkMissing();
            return;
        }

        // Rows for a "No" answer are kept in the draft as typed but nothing reads them.
        if (values.HasMultipleFacilities == false)
        {
            return;
        }

        var method = validation.RequireText(NhsnAppConstants.Identity.Method, values.Method);
        switch (method)
        {
            case null:
                return;
            case ManagingOrgMethod:
                ValidateManagingOrganizationIds(values.ManagingOrganizationIds ?? [], validation);
                break;
            case LocationTypeMethod:
                ValidatePairs(values.LocationTypes ?? [], NhsnAppConstants.Identity.LocationTypes, NhsnAppConstants.Shared.Code, NhsnAppConstants.Identity.Alias,
                    row => (row.Code, row.Alias), validation);
                break;
            case LocationIdentifierMethod:
                ValidatePairs(values.LocationIdentifiers ?? [], NhsnAppConstants.Identity.LocationIdentifiers, NhsnAppConstants.Shared.System, NhsnAppConstants.Shared.Code,
                    row => (row.System, row.Code), validation);
                break;
            case CustomFhirPathMethod:
                validation.RequireText(NhsnAppConstants.Identity.CustomFhirPath, values.CustomFhirPath, FieldValidationRules.MaxCustomFhirPathLength);
                break;
            default:
                validation.AddError(NhsnAppConstants.Identity.Method, OnboardingTaskErrorCodes.InvalidOption);
                break;
        }
    }

    // Only the chosen method's rows count, so switching methods and back doesn't look like a change
    // to rows the user never sees.
    protected override object Canonicalize(IdentityTaskValues values)
    {
        if (values.HasMultipleFacilities != true)
        {
            return new { hasMultipleFacilities = values.HasMultipleFacilities };
        }

        var method = Trimmed(values.Method);
        return new
        {
            hasMultipleFacilities = true,
            method,
            managingOrganizationIds = method == ManagingOrgMethod ? CanonicalSet(values.ManagingOrganizationIds) : [],
            locationTypes = method == LocationTypeMethod
                ? (values.LocationTypes ?? []).Select(row => RowKey(row.Code, row.Alias) ?? string.Empty).Order(StringComparer.Ordinal).ToList()
                : [],
            locationIdentifiers = method == LocationIdentifierMethod
                ? (values.LocationIdentifiers ?? []).Select(row => RowKey(row.System, row.Code) ?? string.Empty).Order(StringComparer.Ordinal).ToList()
                : [],
            customFhirPath = method == CustomFhirPathMethod ? Trimmed(values.CustomFhirPath) : null
        };
    }

    protected override async Task<IdentityTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var section = await _organizationLocationGateway.GetAsync(facilityId, cancellationToken);
        return new IdentityTaskValues
        {
            Method = section?.Method,
            ManagingOrganizationIds = section?.ManagingOrganizationIds ?? [],
            LocationTypes = section?.LocationTypes ?? [],
            LocationIdentifiers = section?.LocationIdentifiers ?? [],
            CustomFhirPath = section?.CustomFhirPath
        };
    }

    protected override async Task WriteValuesToLinkAsync(string facilityId, IdentityTaskValues values, CancellationToken cancellationToken)
    {
        if (values.HasMultipleFacilities != true)
        {
            _logger.LogInformation("Facility {FacilityId} serves one facility from its FHIR server; no Organization Identification rule written.", facilityId);
            return;
        }

        var method = Trimmed(values.Method);
        var section = new LocationOrgSection
        {
            Method = method,
            ManagingOrganizationIds = method == ManagingOrgMethod ? CanonicalSet(values.ManagingOrganizationIds) : [],
            LocationTypes = method == LocationTypeMethod
                ? (values.LocationTypes ?? []).Select(row => new LocationTypeEntry { Code = row.Code.Trim(), Alias = row.Alias.Trim() }).ToList()
                : [],
            LocationIdentifiers = method == LocationIdentifierMethod
                ? (values.LocationIdentifiers ?? []).Select(row => new LocationIdentifierEntry { System = row.System.Trim(), Code = row.Code.Trim() }).ToList()
                : [],
            CustomFhirPath = method == CustomFhirPathMethod ? Trimmed(values.CustomFhirPath) : null
        };

        try
        {
            await _organizationLocationGateway.SaveAsync(new OrganizationLocationConfigurationSave
            {
                FacilityId = facilityId,
                LocationOrg = section
            }, cancellationToken);
        }
        catch (LinkServiceException ex) when (ex.StatusCode == StatusCodes.Status400BadRequest && method == CustomFhirPathMethod)
        {
            // Data Acquisition compiles the FHIRPath and refuses one that doesn't compile. That is the
            // user's value in a bad format, not a Link outage, so it is reported on the field like
            // any other invalid value and nothing is saved.
            throw new OnboardingTaskValidationException(Key, new Dictionary<string, string[]>
            {
                [NhsnAppConstants.Identity.CustomFhirPath] = [OnboardingTaskErrorCodes.InvalidFhirPath]
            });
        }
    }

    protected override IdentityTaskValues OverlayWorkflowFields(IdentityTaskValues values, OnboardingTaskWorkflow workflow) =>
        values with { HasMultipleFacilities = workflow.HasMultipleFacilities };

    protected override OnboardingTaskWorkflow CaptureWorkflowFields(IdentityTaskValues values, OnboardingTaskWorkflow workflow) =>
        workflow with { HasMultipleFacilities = values.HasMultipleFacilities };

    private static void ValidateManagingOrganizationIds(IReadOnlyList<string> ids, TaskValidation validation)
    {
        validation.CheckRowCount(NhsnAppConstants.Identity.ManagingOrganizationIds, ids.Count);

        var completeRows = 0;
        for (var index = 0; index < ids.Count; index++)
        {
            var field = $"{NhsnAppConstants.Identity.ManagingOrganizationIds}[{index}]";
            var id = validation.OptionalText(field, ids[index]);
            if (id is null)
            {
                validation.MarkMissing();
            }
            else if (!FieldValidationRules.IsFhirId(id))
            {
                validation.AddError(field, OnboardingTaskErrorCodes.InvalidFhirId);
            }
            else
            {
                completeRows++;
            }
        }

        if (completeRows == 0)
        {
            validation.MarkMissing();
        }

        FlagDuplicateRows(ids, Trimmed, index => $"{NhsnAppConstants.Identity.ManagingOrganizationIds}[{index}]", validation);
    }

    // Rows of two required parts: a half-filled row keeps the task Incomplete, a repeated pair is a
    // bad value, and at least one complete row is needed.
    private static void ValidatePairs<TRow>(
        IReadOnlyList<TRow> rows,
        string listField,
        string firstField,
        string secondField,
        Func<TRow, (string? First, string? Second)> partsOf,
        TaskValidation validation)
    {
        validation.CheckRowCount(listField, rows.Count);

        var completeRows = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            var (first, second) = partsOf(rows[index]);
            var firstValue = validation.OptionalText(TaskValidation.RowField(listField, index, firstField), first);
            var secondValue = validation.OptionalText(TaskValidation.RowField(listField, index, secondField), second);

            if (firstValue is null || secondValue is null)
            {
                validation.MarkMissing();
            }
            else
            {
                completeRows++;
            }
        }

        if (completeRows == 0)
        {
            validation.MarkMissing();
        }

        FlagDuplicateRows(rows, row => RowKey(partsOf(row).First, partsOf(row).Second),
            index => TaskValidation.RowField(listField, index, secondField), validation);
    }
}

using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Encounter;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Map Encounter Codes: local system and code to Encounter.type rows, owned by Normalization's Code
// Map operation once complete. The code-system list has no Normalization field, so it stays in the
// BFF, as it did in Phase 1's draft. Normalization keys a mapping by system and code, so two rows for
// the same pair are a bad value.
public sealed class EncounterTaskHandler : OnboardingTaskHandler<EncounterTaskValues>
{

    private readonly IEncounterMappingService _encounterMappingService;

    public EncounterTaskHandler(IEncounterMappingService encounterMappingService)
    {
        _encounterMappingService = encounterMappingService;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Encounter;

    protected override void Validate(EncounterTaskValues values, TaskValidation validation)
    {
        var codeSystems = values.CodeSystems ?? [];
        validation.CheckRowCount(NhsnAppConstants.Encounter.CodeSystems, codeSystems.Count);
        for (var index = 0; index < codeSystems.Count; index++)
        {
            validation.OptionalText($"{NhsnAppConstants.Encounter.CodeSystems}[{index}]", codeSystems[index]);
        }

        var rows = values.Mappings ?? [];
        validation.CheckRowCount(NhsnAppConstants.Shared.Mappings, rows.Count);

        var completeRows = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var system = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Shared.System), row.System);
            var code = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Shared.Code), row.Code);
            var encounterType = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Encounter.EncounterType), row.EncounterType);
            validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Encounter.Display), row.Display);

            if (system is null || code is null || encounterType is null)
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

        FlagDuplicateRows(rows, row => RowKey(row.System, row.Code),
            index => TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Shared.Code), validation);
    }

    protected override object Canonicalize(EncounterTaskValues values) => new
    {
        codeSystems = CanonicalSet(values.CodeSystems),
        mappings = (values.Mappings ?? [])
            .Select(row => new
            {
                system = Trimmed(row.System),
                code = Trimmed(row.Code),
                display = Trimmed(row.Display),
                encounterType = Trimmed(row.EncounterType)
            })
            .OrderBy(row => row.system, StringComparer.Ordinal)
            .ThenBy(row => row.code, StringComparer.Ordinal)
            .ThenBy(row => row.encounterType, StringComparer.Ordinal)
            .ToList()
    };

    protected override async Task<EncounterTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var mappings = await _encounterMappingService.GetAsync(cancellationToken);
        return new EncounterTaskValues
        {
            Mappings = mappings
                .Select(mapping => new EncounterTaskRow
                {
                    System = mapping.System,
                    Code = mapping.Code,
                    Display = mapping.Display,
                    EncounterType = mapping.EncounterType
                })
                .ToList()
        };
    }

    protected override Task WriteValuesToLinkAsync(string facilityId, EncounterTaskValues values, CancellationToken cancellationToken) =>
        _encounterMappingService.SaveAsync(
            (values.Mappings ?? [])
                .Select(row => new EncounterMapping
                {
                    System = row.System!.Trim(),
                    Code = row.Code!.Trim(),
                    Display = Trimmed(row.Display),
                    EncounterType = row.EncounterType!.Trim()
                })
                .ToList(),
            cancellationToken);

    protected override EncounterTaskValues OverlayWorkflowFields(EncounterTaskValues values, OnboardingTaskWorkflow workflow) =>
        values with { CodeSystems = workflow.EncounterCodeSystems ?? [] };

    protected override OnboardingTaskWorkflow CaptureWorkflowFields(EncounterTaskValues values, OnboardingTaskWorkflow workflow) =>
        workflow with { EncounterCodeSystems = DistinctInOrder(values.CodeSystems) };
}

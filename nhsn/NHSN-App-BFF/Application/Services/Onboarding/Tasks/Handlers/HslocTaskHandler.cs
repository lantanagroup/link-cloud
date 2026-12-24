using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Hsloc;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Map Location Codes: local location code to HSLOC rows, owned by Normalization once complete. A
// row needs its local code, Location.identifier system and value, and HSLOC code; a half-filled row
// keeps the task Incomplete; two rows for the same local code are a
// bad value, because Normalization keys a mapping by the local code.
public sealed class HslocTaskHandler : OnboardingTaskHandler<HslocTaskValues>
{

    private readonly IHslocMappingService _hslocMappingService;

    public HslocTaskHandler(IHslocMappingService hslocMappingService)
    {
        _hslocMappingService = hslocMappingService;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Hsloc;

    protected override void Validate(HslocTaskValues values, TaskValidation validation)
    {
        var rows = values.Mappings ?? [];
        validation.CheckRowCount(NhsnAppConstants.Shared.Mappings, rows.Count);

        var completeRows = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var sourceCode = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.SourceCode), row.SourceCode);
            var hslocCode = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.HslocCode), row.HslocCode);
            validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.SourceDisplay), row.SourceDisplay);
            var identifierSystem = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.IdentifierSystem), row.IdentifierSystem);
            var identifierValue = validation.OptionalText(TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.IdentifierValue), row.IdentifierValue);

            if (sourceCode is null || hslocCode is null || identifierSystem is null || identifierValue is null)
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

        FlagDuplicateRows(rows, row => Trimmed(row.SourceCode),
            index => TaskValidation.RowField(NhsnAppConstants.Shared.Mappings, index, NhsnAppConstants.Hsloc.SourceCode), validation);
    }

    // Row order means nothing to Normalization. Half-filled rows are kept, so adding one to a
    // completed task still counts as a change.
    protected override object Canonicalize(HslocTaskValues values) => new
    {
        mappings = (values.Mappings ?? [])
            .Select(row => new
            {
                sourceCode = Trimmed(row.SourceCode),
                sourceDisplay = Trimmed(row.SourceDisplay),
                identifierSystem = Trimmed(row.IdentifierSystem),
                identifierValue = Trimmed(row.IdentifierValue),
                hslocCode = Trimmed(row.HslocCode)
            })
            .OrderBy(row => row.sourceCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.sourceCode, StringComparer.Ordinal)
            .ThenBy(row => row.hslocCode, StringComparer.Ordinal)
            .ToList()
    };

    protected override async Task<HslocTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var mappings = await _hslocMappingService.GetAsync(cancellationToken);
        return new HslocTaskValues
        {
            Mappings = mappings
                .Select(mapping => new HslocTaskRow
                {
                    SourceCode = mapping.SourceCode,
                    SourceDisplay = mapping.SourceDisplay,
                    IdentifierSystem = mapping.IdentifierSystem,
                    IdentifierValue = mapping.IdentifierValue,
                    HslocCode = mapping.HslocCode
                })
                .ToList()
        };
    }

    protected override Task WriteValuesToLinkAsync(string facilityId, HslocTaskValues values, CancellationToken cancellationToken) =>
        _hslocMappingService.SaveAsync(
            (values.Mappings ?? [])
                .Select(row => new HslocMapping
                {
                    SourceCode = row.SourceCode!.Trim(),
                    SourceDisplay = Trimmed(row.SourceDisplay),
                    IdentifierSystem = Trimmed(row.IdentifierSystem),
                    IdentifierValue = Trimmed(row.IdentifierValue),
                    HslocCode = row.HslocCode!.Trim()
                })
                .ToList(),
            cancellationToken);
}

using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// Collects one task save's validation outcome: field errors make it Invalid (422, nothing saved), a
// missing required value makes it Incomplete, and neither makes it Complete as far as the values go
// (evidence is checked separately, in OnboardingTaskEvidence).
public sealed class TaskValidation
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool IsMissingRequired { get; private set; }

    public bool HasErrors => _errors.Count > 0;

    public void AddError(string field, string errorCode)
    {
        if (!_errors.TryGetValue(field, out var codes))
        {
            codes = [];
            _errors[field] = codes;
        }

        if (!codes.Contains(errorCode, StringComparer.Ordinal))
        {
            codes.Add(errorCode);
        }
    }

    public void MarkMissing() => IsMissingRequired = true;

    // A required string: blank marks the task Incomplete, too long is an error. Returns the trimmed
    // value, or null when blank.
    public string? RequireText(string field, string? value, int maxLength = FieldValidationRules.MaxTaskTextLength)
    {
        var trimmed = OptionalText(field, value, maxLength);
        if (trimmed is null)
        {
            MarkMissing();
        }

        return trimmed;
    }

    public string? OptionalText(string field, string? value, int maxLength = FieldValidationRules.MaxTaskTextLength)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Length > maxLength)
        {
            AddError(field, OnboardingTaskErrorCodes.TooLong);
        }

        return trimmed;
    }

    public void CheckRowCount(string field, int count)
    {
        if (count > FieldValidationRules.MaxTaskRows)
        {
            AddError(field, OnboardingTaskErrorCodes.TooManyRows);
        }
    }

    public IReadOnlyDictionary<string, string[]> Errors =>
        _errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);

    // Field path for row `index` of a list, e.g. mappings[3].hslocCode - the shape the UI resolves
    // back to a row.
    public static string RowField(string list, int index, string field) => $"{list}[{index}].{field}";

    // Throws a 422 invalidOption for `field` when an enum request value is not a member (the JSON
    // converter also binds numbers). Call it before the write lock.
    public static void ThrowInvalidOptionException<TEnum>(OnboardingTaskKey task, string field, TEnum value) where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new OnboardingTaskValidationException(task,
                new Dictionary<string, string[]> { [field] = [OnboardingTaskErrorCodes.InvalidOption] });
        }
    }
}

// One task's values, parsed, checked and fingerprinted.
public sealed class TaskEvaluation
{
    // The typed values (one of the *TaskValues records), for the handler that produced them.
    public required object Values { get; init; }

    // The values as the UI sends and receives them, and as DraftJson stores them.
    public required JsonElement ValuesJson { get; init; }

    public required IReadOnlyDictionary<string, string[]> Errors { get; init; }

    public required bool IsMissingRequired { get; init; }

    public required string DataHash { get; init; }

    public bool IsInvalid => Errors.Count > 0;

    // Every required value is present and valid. Evidence is checked separately.
    public bool IsComplete => !IsInvalid && !IsMissingRequired;

    public string DraftJson => ValuesJson.GetRawText();
}

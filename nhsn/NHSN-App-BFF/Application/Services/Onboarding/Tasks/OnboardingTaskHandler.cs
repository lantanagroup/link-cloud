using System.Text.Json;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The JSON and hashing plumbing every task handler shares, so each handler states only its own
// rules: what counts as invalid or missing, what goes into the fingerprint, and which gateways own
// the values.
public abstract class OnboardingTaskHandler<TValues> : IOnboardingTaskHandler
    where TValues : class
{
    // The field key for a body that doesn't parse as this task's values at all.
    private const string BodyField = "$";

    public abstract OnboardingTaskKey Key { get; }

    public TaskEvaluation Evaluate(JsonElement values)
    {
        TValues? parsed;
        try
        {
            parsed = values.ValueKind == JsonValueKind.Object
                ? values.Deserialize<TValues>(OnboardingTaskJson.Options)
                : null;
        }
        catch (JsonException)
        {
            parsed = null;
        }

        return parsed is null ? Unparseable() : Evaluate(parsed);
    }

    public TaskEvaluation EvaluateDraft(string draftJson)
    {
        try
        {
            using var document = JsonDocument.Parse(draftJson);
            return Evaluate(document.RootElement);
        }
        catch (JsonException)
        {
            return Unparseable();
        }
    }

    public async Task<TaskEvaluation> ReadFromLinkAsync(string facilityId, OnboardingTaskWorkflow workflow, CancellationToken cancellationToken = default)
    {
        var values = await ReadValuesFromLinkAsync(facilityId, cancellationToken);
        return Evaluate(OverlayWorkflowFields(values, workflow));
    }

    public Task WriteToLinkAsync(string facilityId, TaskEvaluation evaluation, CancellationToken cancellationToken = default) =>
        WriteValuesToLinkAsync(facilityId, Typed(evaluation), cancellationToken);

    public OnboardingTaskWorkflow CaptureWorkflowFields(TaskEvaluation evaluation, OnboardingTaskWorkflow workflow) =>
        CaptureWorkflowFields(Typed(evaluation), workflow);

    // Adds field errors (bad format) and marks missing required values. Must agree with what the UI
    // shows, since the UI keeps the typed value and the field shows the code this returns.
    protected abstract void Validate(TValues values, TaskValidation validation);

    // The configuration values as one object, trimmed and sorted so that a cosmetic difference
    // (whitespace, row order where order means nothing) never changes the hash. BFF-held
    // acknowledgements are left out: they gate completion but nothing is checked against them.
    protected abstract object Canonicalize(TValues values);

    protected abstract Task<TValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken);

    protected abstract Task WriteValuesToLinkAsync(string facilityId, TValues values, CancellationToken cancellationToken);

    protected virtual TValues OverlayWorkflowFields(TValues values, OnboardingTaskWorkflow workflow) => values;

    protected virtual OnboardingTaskWorkflow CaptureWorkflowFields(TValues values, OnboardingTaskWorkflow workflow) => workflow;

    // Trimmed, distinct (ignoring case) and sorted - for lists whose order means nothing.
    protected static IReadOnlyList<string> CanonicalSet(IEnumerable<string?>? values) =>
        DistinctInOrder(values).Order(StringComparer.Ordinal).ToList();

    // Trimmed and distinct (ignoring case), each where it first appears - for lists the screen shows in order.
    protected static IReadOnlyList<string> DistinctInOrder(IEnumerable<string?>? values) =>
        (values ?? [])
            .Select(value => value?.Trim())
            .OfType<string>()
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    protected static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // Flags every row whose key (compared ignoring case) repeats an earlier row's. The first
    // occurrence stays clean, so the error lands on the row the user just added. A null key - a row
    // not complete enough to compare - is skipped; the caller treats it as missing.
    protected static void FlagDuplicateRows<TRow>(
        IReadOnlyList<TRow> rows,
        Func<TRow, string?> keyOf,
        Func<int, string> fieldOf,
        TaskValidation validation)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < rows.Count; index++)
        {
            var key = keyOf(rows[index]);
            if (key is not null && !seen.Add(key))
            {
                validation.AddError(fieldOf(index), OnboardingTaskErrorCodes.DuplicateRow);
            }
        }
    }

    // A composite row key, or null when any part is blank. The separator can't appear in a trimmed
    // code, so two different rows never collide.
    protected static string? RowKey(params string?[] parts) =>
        parts.Any(string.IsNullOrWhiteSpace) ? null : string.Join('\u001f', parts.Select(part => part!.Trim()));

    private TaskEvaluation Evaluate(TValues values)
    {
        var validation = new TaskValidation();
        Validate(values, validation);

        return new TaskEvaluation
        {
            Values = values,
            ValuesJson = JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options),
            Errors = validation.Errors,
            IsMissingRequired = validation.IsMissingRequired,
            DataHash = OnboardingTaskSave.ComputeHash(JsonSerializer.Serialize(Canonicalize(values), OnboardingTaskJson.Options))
        };
    }

    private static TaskEvaluation Unparseable() => new()
    {
        Values = new object(),
        ValuesJson = JsonSerializer.SerializeToElement(new { }, OnboardingTaskJson.Options),
        Errors = new Dictionary<string, string[]> { [BodyField] = [OnboardingTaskErrorCodes.InvalidFormat] },
        IsMissingRequired = true,
        DataHash = string.Empty
    };

    private static TValues Typed(TaskEvaluation evaluation) =>
        evaluation.Values as TValues
        ?? throw new InvalidOperationException($"An unparseable evaluation reached {typeof(TValues).Name}; the caller must refuse invalid values first.");
}

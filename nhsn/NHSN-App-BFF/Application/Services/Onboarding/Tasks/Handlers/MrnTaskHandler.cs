using LantanaGroup.Link.Nhsn.App.Bff.Settings;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;

// Map MRN Rules. No Link service owns which identifier is the usable MRN, so complete values go to
// MrnIntakeRecords through IMrnIntakeService, as in Phase 1.
//
// The required questions and their conditional follow-ups mirror the Phase 1 step's validate.ts, and
// the element/operator table mirrors its rules.ts, so the server and the form agree on what is
// complete.
public sealed class MrnTaskHandler : OnboardingTaskHandler<MrnTaskValues>
{
    // The option value that asks for free text alongside a "select all that apply" answer.




    private static readonly string[] BaseOperators = [NhsnAppConstants.MrnRules.MustBePresent, NhsnAppConstants.MrnRules.EqualsOperator];
    private static readonly string[] OperatorsNeedingValue = [NhsnAppConstants.MrnRules.EqualsOperator, NhsnAppConstants.MrnRules.GreaterThan, NhsnAppConstants.MrnRules.LessThan];

    // Patient.identifier fields a rule can target, and the operators each allows.
    private static readonly Dictionary<string, string[]> OperatorsByElement = new(StringComparer.Ordinal)
    {
        ["value"] = BaseOperators,
        ["type"] = BaseOperators,
        ["system"] = BaseOperators,
        ["use"] = BaseOperators,
        ["assigner"] = BaseOperators,
        [NhsnAppConstants.MrnRules.PeriodStartElement] = [.. BaseOperators, NhsnAppConstants.MrnRules.GreaterThan, NhsnAppConstants.MrnRules.LessThan],
        [NhsnAppConstants.MrnRules.PeriodEndElement] = [.. BaseOperators, NhsnAppConstants.MrnRules.GreaterThan, NhsnAppConstants.MrnRules.LessThan, NhsnAppConstants.MrnRules.Absent]
    };

    private readonly IMrnIntakeService _mrnIntakeService;

    public MrnTaskHandler(IMrnIntakeService mrnIntakeService)
    {
        _mrnIntakeService = mrnIntakeService;
    }

    public override OnboardingTaskKey Key => OnboardingTaskKey.Mrn;

    protected override void Validate(MrnTaskValues values, TaskValidation validation)
    {
        RequireAnswer(values.HasMultipleMrn, validation);
        if (values.HasMultipleMrn == true)
        {
            RequireSelection(values.MultipleMrnTypes, values.MultipleMrnOtherText,
                NhsnAppConstants.Mrn.MultipleMrnTypes, NhsnAppConstants.Mrn.MultipleMrnOtherText, validation);
            RequireSelection(values.UserFacingIdentifierNames, otherText: null,
                NhsnAppConstants.Mrn.UserFacingIdentifierNames, otherTextField: null, validation);

            RequireAnswer(values.IsCalledMrn, validation);
            if (values.IsCalledMrn == false)
            {
                validation.RequireText(NhsnAppConstants.Mrn.OtherTermUsed, values.OtherTermUsed);
            }

            RequireAnswer(values.CanSearchByIdentifier, validation);
        }

        RequireAnswer(values.VariesByFacility, validation);
        if (values.VariesByFacility == true)
        {
            RequireSelection(values.VarianceTypes, values.VarianceOtherText, NhsnAppConstants.Mrn.VarianceTypes, NhsnAppConstants.Mrn.VarianceOtherText, validation);
        }

        RequireAnswer(values.ChangesOverTime, validation);
        if (values.ChangesOverTime == true)
        {
            RequireSelection(values.ChangeTypes, values.ChangeOtherText, NhsnAppConstants.Mrn.ChangeTypes, NhsnAppConstants.Mrn.ChangeOtherText, validation);
        }

        ValidateRules(values.Rules ?? [], validation);
    }

    // Rule order means nothing to the matcher, so rules are sorted. Observations only drive the rule
    // builder's per-patient view and are left out.
    protected override object Canonicalize(MrnTaskValues values) => new
    {
        hasMultipleMrn = values.HasMultipleMrn,
        multipleMrnTypes = CanonicalSet(values.MultipleMrnTypes),
        multipleMrnOtherText = Trimmed(values.MultipleMrnOtherText),
        userFacingIdentifierNames = CanonicalSet(values.UserFacingIdentifierNames),
        isCalledMrn = values.IsCalledMrn,
        otherTermUsed = Trimmed(values.OtherTermUsed),
        canSearchByIdentifier = values.CanSearchByIdentifier,
        variesByFacility = values.VariesByFacility,
        varianceTypes = CanonicalSet(values.VarianceTypes),
        varianceOtherText = Trimmed(values.VarianceOtherText),
        changesOverTime = values.ChangesOverTime,
        changeTypes = CanonicalSet(values.ChangeTypes),
        changeOtherText = Trimmed(values.ChangeOtherText),
        sampleSource = values.SampleSource,
        rules = (values.Rules ?? [])
            .Select(rule => new
            {
                element = Trimmed(rule.Element),
                rule = Trimmed(rule.Rule),
                value = Trimmed(rule.Value),
                patientId = Trimmed(rule.PatientId),
                identifierIndex = rule.IdentifierIndex
            })
            .OrderBy(rule => rule.element, StringComparer.Ordinal)
            .ThenBy(rule => rule.rule, StringComparer.Ordinal)
            .ThenBy(rule => rule.value, StringComparer.Ordinal)
            .ThenBy(rule => rule.patientId, StringComparer.Ordinal)
            .ThenBy(rule => rule.identifierIndex)
            .ToList()
    };

    protected override async Task<MrnTaskValues> ReadValuesFromLinkAsync(string facilityId, CancellationToken cancellationToken)
    {
        var intake = await _mrnIntakeService.GetAsync(cancellationToken);
        if (intake is null)
        {
            return new MrnTaskValues();
        }

        return new MrnTaskValues
        {
            HasMultipleMrn = intake.HasMultipleMrn,
            MultipleMrnTypes = intake.MultipleMrnTypes,
            MultipleMrnOtherText = intake.MultipleMrnOtherText,
            UserFacingIdentifierNames = intake.UserFacingIdentifierNames,
            IsCalledMrn = intake.IsCalledMrn,
            OtherTermUsed = intake.OtherTermUsed,
            CanSearchByIdentifier = intake.CanSearchByIdentifier,
            VariesByFacility = intake.VariesByFacility,
            VarianceTypes = intake.VarianceTypes,
            VarianceOtherText = intake.VarianceOtherText,
            ChangesOverTime = intake.ChangesOverTime,
            ChangeTypes = intake.ChangeTypes,
            ChangeOtherText = intake.ChangeOtherText,
            Rules = intake.Rules,
            Observations = intake.Observations,
            SampleSource = intake.SampleSource
        };
    }

    // Answers only asked after an earlier Yes fall back to false here; validation has already
    // required every question that was actually asked.
    protected override Task WriteValuesToLinkAsync(string facilityId, MrnTaskValues values, CancellationToken cancellationToken) =>
        _mrnIntakeService.SaveAsync(new MrnIntakeResponse
        {
            HasMultipleMrn = values.HasMultipleMrn ?? false,
            MultipleMrnTypes = CanonicalSet(values.MultipleMrnTypes),
            MultipleMrnOtherText = Trimmed(values.MultipleMrnOtherText),
            UserFacingIdentifierNames = CanonicalSet(values.UserFacingIdentifierNames),
            IsCalledMrn = values.IsCalledMrn ?? false,
            OtherTermUsed = Trimmed(values.OtherTermUsed),
            CanSearchByIdentifier = values.CanSearchByIdentifier ?? false,
            VariesByFacility = values.VariesByFacility ?? false,
            VarianceTypes = CanonicalSet(values.VarianceTypes),
            VarianceOtherText = Trimmed(values.VarianceOtherText),
            ChangesOverTime = values.ChangesOverTime ?? false,
            ChangeTypes = CanonicalSet(values.ChangeTypes),
            ChangeOtherText = Trimmed(values.ChangeOtherText),
            Rules = (values.Rules ?? [])
                .Select((rule, index) => rule with
                {
                    Ordinal = index + 1,
                    Element = Clean(rule.Element),
                    Rule = Clean(rule.Rule),
                    Value = Clean(rule.Value),
                    PatientId = Trimmed(rule.PatientId)
                })
                .ToList(),
            Observations = values.Observations ?? [],
            SampleSource = values.SampleSource
        }, cancellationToken);

    private static void RequireAnswer(bool? answer, TaskValidation validation)
    {
        if (answer is null)
        {
            validation.MarkMissing();
        }
    }

    private static void RequireSelection(
        IReadOnlyList<string>? selected,
        string? otherText,
        string field,
        string? otherTextField,
        TaskValidation validation)
    {
        var options = selected ?? [];
        validation.CheckRowCount(field, options.Count);
        for (var index = 0; index < options.Count; index++)
        {
            validation.OptionalText($"{field}[{index}]", options[index]);
        }

        if (CanonicalSet(options).Count == 0)
        {
            validation.MarkMissing();
        }

        if (otherTextField is not null && options.Contains(NhsnAppConstants.MrnRules.OtherOption, StringComparer.Ordinal))
        {
            validation.RequireText(otherTextField, otherText);
        }
    }

    private static void ValidateRules(IReadOnlyList<MrnIdentifierRuleResponse> rules, TaskValidation validation)
    {
        validation.CheckRowCount(NhsnAppConstants.Mrn.Rules, rules.Count);
        if (rules.Count == 0)
        {
            validation.MarkMissing();
        }

        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            var element = Clean(rule.Element);
            var ruleOperator = Clean(rule.Rule);

            if (!OperatorsByElement.TryGetValue(element, out var allowed))
            {
                validation.AddError(TaskValidation.RowField(NhsnAppConstants.Mrn.Rules, index, NhsnAppConstants.Mrn.Element), OnboardingTaskErrorCodes.InvalidOption);
                continue;
            }

            if (!allowed.Contains(ruleOperator, StringComparer.Ordinal))
            {
                validation.AddError(TaskValidation.RowField(NhsnAppConstants.Mrn.Rules, index, NhsnAppConstants.Mrn.Rule), OnboardingTaskErrorCodes.InvalidOption);
                continue;
            }

            var valueField = TaskValidation.RowField(NhsnAppConstants.Mrn.Rules, index, NhsnAppConstants.Mrn.Value);
            if (OperatorsNeedingValue.Contains(ruleOperator, StringComparer.Ordinal))
            {
                validation.RequireText(valueField, rule.Value);
            }
            else
            {
                validation.OptionalText(valueField, rule.Value);
            }
        }

        FlagDuplicateRows(rules,
            rule => RowKey(rule.Element, rule.Rule, Scope(rule), string.IsNullOrWhiteSpace(rule.Value) ? "-" : rule.Value),
            index => TaskValidation.RowField(NhsnAppConstants.Mrn.Rules, index, NhsnAppConstants.Mrn.Rule), validation);

        FlagContradictions(rules, validation);
    }

    // Two rules on the same element and scope that no identifier can satisfy together: "must be
    // absent" next to anything that needs the element present, or "equals" with two different values.
    private static void FlagContradictions(IReadOnlyList<MrnIdentifierRuleResponse> rules, TaskValidation validation)
    {
        var indexed = rules
            .Select((rule, index) => (Rule: rule, Index: index))
            .Where(entry => OperatorsByElement.ContainsKey(Clean(entry.Rule.Element)))
            .GroupBy(entry => (Element: Clean(entry.Rule.Element), Scope: Scope(entry.Rule)));

        foreach (var group in indexed)
        {
            var entries = group.ToList();
            var hasAbsent = entries.Any(entry => Clean(entry.Rule.Rule) == NhsnAppConstants.MrnRules.Absent);
            var requiresPresent = entries.Any(entry => Clean(entry.Rule.Rule) != NhsnAppConstants.MrnRules.Absent);
            var distinctEquals = entries
                .Where(entry => Clean(entry.Rule.Rule) == NhsnAppConstants.MrnRules.EqualsOperator && !string.IsNullOrWhiteSpace(entry.Rule.Value))
                .Select(entry => Clean(entry.Rule.Value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if ((hasAbsent && requiresPresent) || distinctEquals > 1)
            {
                // The first rule of the group stays clean, like a duplicate, so the error lands on
                // the rule that introduced the conflict.
                foreach (var entry in entries.Skip(1))
                {
                    validation.AddError(TaskValidation.RowField(NhsnAppConstants.Mrn.Rules, entry.Index, NhsnAppConstants.Mrn.Rule), OnboardingTaskErrorCodes.ContradictoryRule);
                }
            }
        }
    }

    // The rule fields are declared non-null, but a JSON null still arrives as null.
    private static string Clean(string? value) => value?.Trim() ?? string.Empty;

    // A rule added from one patient's identifier card applies to that identifier only; a rule from
    // the plain list applies to every identifier. Rules in different scopes can't conflict.
    private static string Scope(MrnIdentifierRuleResponse rule) =>
        rule.PatientId is { } patientId && !string.IsNullOrWhiteSpace(patientId)
            ? $"{patientId.Trim()}#{rule.IdentifierIndex}"
            : "*";
}

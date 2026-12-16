using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class MrnTaskHandlerTests
{
    // Every question answered No except the ones whose follow-ups are under test, plus one rule.
    private static readonly MrnTaskValues Minimal = new()
    {
        HasMultipleMrn = false,
        VariesByFacility = false,
        ChangesOverTime = false,
        Rules = [Rule("type", "equals", "MR")],
        SampleSource = MrnSampleSource.Upload
    };

    private readonly Mock<IMrnIntakeService> _mrnIntakeService = new();
    private readonly MrnTaskHandler _handler;

    public MrnTaskHandlerTests()
    {
        _handler = new MrnTaskHandler(_mrnIntakeService.Object);
    }

    [Fact]
    public void Minimal_IsComplete()
    {
        _handler.Evaluate(Json(Minimal)).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void UnansweredQuestion_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(Minimal with { ChangesOverTime = null }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void YesWithoutFollowUps_IsIncomplete()
    {
        _handler.Evaluate(Json(Minimal with { HasMultipleMrn = true })).IsComplete.Should().BeFalse();
    }

    [Fact]
    public void OtherWithoutText_IsIncomplete()
    {
        _handler.Evaluate(Json(Minimal with { VariesByFacility = true, VarianceTypes = ["other"] })).IsComplete.Should().BeFalse();
        _handler.Evaluate(Json(Minimal with { VariesByFacility = true, VarianceTypes = ["other"], VarianceOtherText = "By unit" }))
            .IsComplete.Should().BeTrue();
    }

    [Fact]
    public void NoRules_IsIncomplete()
    {
        _handler.Evaluate(Json(Minimal with { Rules = [] })).IsComplete.Should().BeFalse();
    }

    [Fact]
    public void EqualsWithoutValue_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(Minimal with { Rules = [Rule("type", "equals", "")] }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Theory]
    [InlineData("nickname", "equals", "rules[0].element")]
    [InlineData("type", "greater_than", "rules[0].rule")]
    [InlineData("periodStart", "absent", "rules[0].rule")]
    public void OperatorTheElementDoesNotAllow_IsInvalid(string element, string rule, string expectedField)
    {
        _handler.Evaluate(Json(Minimal with { Rules = [Rule(element, rule, "x")] }))
            .Errors.Should().ContainKey(expectedField).WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
    }

    [Fact]
    public void RepeatedRule_IsInvalid()
    {
        _handler.Evaluate(Json(Minimal with { Rules = [Rule("type", "equals", "MR"), Rule("type", "equals", "MR")] }))
            .Errors.Should().ContainKey("rules[1].rule").WhoseValue.Should().Contain(OnboardingTaskErrorCodes.DuplicateRow);
    }

    [Fact]
    public void AbsentNextToPresent_IsContradictory()
    {
        _handler.Evaluate(Json(Minimal with { Rules = [Rule("periodEnd", "must_be_present", ""), Rule("periodEnd", "absent", "")] }))
            .Errors.Should().ContainKey("rules[1].rule").WhoseValue.Should().Contain(OnboardingTaskErrorCodes.ContradictoryRule);
    }

    [Fact]
    public void TwoDifferentEquals_AreContradictory()
    {
        _handler.Evaluate(Json(Minimal with { Rules = [Rule("type", "equals", "MR"), Rule("type", "equals", "PI")] }))
            .Errors.Should().ContainKey("rules[1].rule");
    }

    [Fact]
    public void RulesInDifferentScopes_DoNotConflict()
    {
        var patientScoped = Rule("type", "equals", "PI") with { PatientId = "patient-1", IdentifierIndex = 0 };

        _handler.Evaluate(Json(Minimal with { Rules = [Rule("type", "equals", "MR"), patientScoped] })).IsInvalid.Should().BeFalse();
    }

    [Fact]
    public void Hash_IgnoresRuleOrderAndObservations()
    {
        var rules = new[] { Rule("type", "equals", "MR"), Rule("system", "must_be_present", "") };
        var baseline = _handler.Evaluate(Json(Minimal with { Rules = rules })).DataHash;

        _handler.Evaluate(Json(Minimal with
        {
            Rules = rules.Reverse().ToList(),
            Observations = [new MrnObservationResponse { PatientId = "p1", Elements = ["type"] }]
        })).DataHash.Should().Be(baseline);
    }

    [Fact]
    public async Task WriteToLink_RenumbersRulesAndKeepsTheSampleSource()
    {
        MrnIntakeResponse? saved = null;
        _mrnIntakeService.Setup(s => s.SaveAsync(It.IsAny<MrnIntakeResponse>(), It.IsAny<CancellationToken>()))
            .Callback<MrnIntakeResponse, CancellationToken>((intake, _) => saved = intake)
            .Returns(Task.CompletedTask);

        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Minimal with
        {
            Rules = [Rule("type", "equals", " MR ") with { Ordinal = 7 }]
        })));

        saved.Should().NotBeNull();
        saved!.Rules.Should().ContainSingle().Which.Should().Match<MrnIdentifierRuleResponse>(rule => rule.Ordinal == 1 && rule.Value == "MR");
        saved.SampleSource.Should().Be(MrnSampleSource.Upload);
        saved.HasMultipleMrn.Should().BeFalse();
    }

    private static MrnIdentifierRuleResponse Rule(string element, string rule, string value) =>
        new() { Element = element, Rule = rule, Value = value };

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

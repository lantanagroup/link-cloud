using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Encounter;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Hsloc;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

// Location Codes and Encounter Codes share the mapping-row rules: a half-filled row keeps the task
// Incomplete, a repeated key is a bad value, and at least one complete row is needed.
[Trait("Category", "UnitTests")]
public class MappingTaskHandlerTests
{
    private readonly Mock<IHslocMappingService> _hslocService = new();
    private readonly Mock<IEncounterMappingService> _encounterService = new();
    private readonly HslocTaskHandler _hsloc;
    private readonly EncounterTaskHandler _encounter;

    public MappingTaskHandlerTests()
    {
        _hsloc = new HslocTaskHandler(_hslocService.Object);
        _encounter = new EncounterTaskHandler(_encounterService.Object);
    }

    [Fact]
    public void Hsloc_OneCompleteRow_IsComplete()
    {
        var values = new HslocTaskValues
        {
            Mappings =
            [
                new HslocTaskRow
                {
                    SourceCode = "ICU-1",
                    IdentifierSystem = "urn:oid:2.16.840.1.113883.4.642",
                    IdentifierValue = "ICU-1",
                    HslocCode = "1025-6"
                }
            ]
        };

        _hsloc.Evaluate(Json(values)).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Hsloc_RowWithoutLocationIdentifier_IsIncompleteNotInvalid()
    {
        var evaluation = _hsloc.Evaluate(Json(Hsloc(("ICU-1", "1025-6"))));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Hsloc_NoRows_IsIncomplete()
    {
        var evaluation = _hsloc.Evaluate(Json(new HslocTaskValues()));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Hsloc_HalfFilledRow_IsIncompleteNotInvalid()
    {
        var evaluation = _hsloc.Evaluate(Json(Hsloc(("ICU-1", "1025-6"), ("ICU-2", null))));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Hsloc_RepeatedSourceCode_IsInvalidOnTheLaterRow()
    {
        var evaluation = _hsloc.Evaluate(Json(Hsloc(("ICU-1", "1025-6"), (" icu-1 ", "1027-2"))));

        evaluation.Errors.Should().ContainKey("mappings[1].sourceCode")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.DuplicateRow);
        evaluation.Errors.Should().NotContainKey("mappings[0].sourceCode");
    }

    [Fact]
    public void Hsloc_RepeatedIdentifierSystemAndValue_IsInvalidOnTheLaterRow()
    {
        var values = new HslocTaskValues
        {
            Mappings =
            [
                new HslocTaskRow { SourceCode = "ICU-3W", HslocCode = "1025-6", IdentifierSystem = "https://hospital.org/fhir/location-id", IdentifierValue = "LOC-3W" },
                new HslocTaskRow { SourceCode = "NICU", HslocCode = "1027-2", IdentifierSystem = "https://hospital.org/fhir/location-id", IdentifierValue = " loc-3w " }
            ]
        };

        var evaluation = _hsloc.Evaluate(Json(values));

        evaluation.Errors.Should().ContainSingle()
            .Which.Key.Should().Be("mappings[1].identifierValue");
    }

    [Fact]
    public void Hsloc_Hash_IgnoresRowOrderAndWhitespace_ButSeesANewRow()
    {
        var baseline = _hsloc.Evaluate(Json(Hsloc(("A", "1"), ("B", "2")))).DataHash;

        _hsloc.Evaluate(Json(Hsloc((" B", "2 "), ("A", "1")))).DataHash.Should().Be(baseline);
        _hsloc.Evaluate(Json(Hsloc(("A", "1"), ("B", "2"), ("C", null)))).DataHash.Should().NotBe(baseline);
    }

    [Fact]
    public async Task Hsloc_WriteToLink_SendsTrimmedRows()
    {
        IReadOnlyList<HslocMapping>? sent = null;
        _hslocService.Setup(s => s.SaveAsync(It.IsAny<IReadOnlyList<HslocMapping>>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<HslocMapping>, CancellationToken>((mappings, _) => sent = mappings)
            .Returns(Task.CompletedTask);

        await _hsloc.WriteToLinkAsync(TaskRows.FacilityId, _hsloc.Evaluate(Json(Hsloc((" ICU-1 ", "1025-6")))));

        sent.Should().ContainSingle().Which.Should().BeEquivalentTo(new HslocMapping { SourceCode = "ICU-1", HslocCode = "1025-6" });
    }

    [Fact]
    public void Encounter_RepeatedSystemAndCode_IsInvalid()
    {
        var values = new EncounterTaskValues
        {
            Mappings =
            [
                new EncounterTaskRow { System = "local", Code = "IP", EncounterType = "IMP" },
                new EncounterTaskRow { System = "LOCAL", Code = "ip", EncounterType = "AMB" }
            ]
        };

        _encounter.Evaluate(Json(values)).Errors.Should().ContainKey("mappings[1].code");
    }

    [Fact]
    public void Encounter_SameCodeInDifferentSystems_IsComplete()
    {
        var values = new EncounterTaskValues
        {
            Mappings =
            [
                new EncounterTaskRow { System = "a", Code = "IP", EncounterType = "IMP" },
                new EncounterTaskRow { System = "b", Code = "IP", EncounterType = "IMP" }
            ]
        };

        _encounter.Evaluate(Json(values)).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Encounter_CodeSystemsAreCapturedAndOverlaid()
    {
        var evaluation = _encounter.Evaluate(Json(new EncounterTaskValues
        {
            CodeSystems = [" urn:local ", "urn:local", "urn:other"],
            Mappings = [new EncounterTaskRow { System = "urn:local", Code = "IP", EncounterType = "IMP" }]
        }));

        var workflow = _encounter.CaptureWorkflowFields(evaluation, OnboardingTaskWorkflow.Empty);

        workflow.EncounterCodeSystems.Should().Equal("urn:local", "urn:other");
    }

    // The screen shows one card per code system in this order, so it must survive a save and reload.
    [Fact]
    public async Task Encounter_CodeSystemsKeepCreationOrderThroughSaveAndReload()
    {
        _encounterService.Setup(s => s.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new EncounterMapping { System = "https://a.org/fhir", Code = "OP", EncounterType = "AMB" },
                new EncounterMapping { System = "https://z.org/fhir", Code = "IP", EncounterType = "IMP" }
            ]);
        var evaluation = _encounter.Evaluate(Json(new EncounterTaskValues
        {
            CodeSystems = ["https://z.org/fhir", "https://a.org/fhir"]
        }));

        var workflow = _encounter.CaptureWorkflowFields(evaluation, OnboardingTaskWorkflow.Empty);
        var reloaded = await _encounter.ReadFromLinkAsync(TaskRows.FacilityId, workflow);

        reloaded.ValuesJson.GetProperty("codeSystems").EnumerateArray().Select(system => system.GetString())
            .Should().Equal("https://z.org/fhir", "https://a.org/fhir");
    }

    // The UI refuses addresses differing only in case; this covers a save that did not come from it.
    [Fact]
    public void Encounter_CaseDuplicateCodeSystems_KeepTheFirstAndDropBlanks()
    {
        var evaluation = _encounter.Evaluate(Json(new EncounterTaskValues
        {
            CodeSystems = ["urn:Zed", " ", "urn:alpha", "urn:zed"]
        }));

        var workflow = _encounter.CaptureWorkflowFields(evaluation, OnboardingTaskWorkflow.Empty);

        workflow.EncounterCodeSystems.Should().Equal("urn:Zed", "urn:alpha");
    }

    [Fact]
    public void Encounter_CodeSystemOrderDoesNotChangeTheDataHash()
    {
        EncounterTaskValues Values(params string[] systems) => new() { CodeSystems = systems };

        var forward = _encounter.Evaluate(Json(Values("urn:z", "urn:a")));
        var reversed = _encounter.Evaluate(Json(Values("urn:a", "urn:z")));

        forward.DataHash.Should().Be(reversed.DataHash);
    }

    [Fact]
    public async Task Encounter_ReadFromLink_TakesCodeSystemsFromTheWorkflow()
    {
        _encounterService.Setup(s => s.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([new EncounterMapping { System = "urn:local", Code = "IP", EncounterType = "IMP" }]);

        var evaluation = await _encounter.ReadFromLinkAsync(TaskRows.FacilityId,
            new OnboardingTaskWorkflow { EncounterCodeSystems = ["urn:local"] });

        evaluation.ValuesJson.GetProperty("codeSystems")[0].GetString().Should().Be("urn:local");
        evaluation.IsComplete.Should().BeTrue();
    }

    private static HslocTaskValues Hsloc(params (string? Source, string? Hsloc)[] rows) => new()
    {
        Mappings = rows.Select(row => new HslocTaskRow { SourceCode = row.Source, HslocCode = row.Hsloc }).ToList()
    };

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

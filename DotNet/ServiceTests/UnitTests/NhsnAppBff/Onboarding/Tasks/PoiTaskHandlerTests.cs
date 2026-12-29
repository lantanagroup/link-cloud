using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class PoiTaskHandlerTests
{
    private readonly Mock<IPatientListGateway> _patientListGateway = new();
    private readonly Mock<ICensusConfigurationGateway> _censusGateway = new();
    private readonly Mock<ICensusSnapshotService> _snapshots = new();
    private readonly PoiTaskHandler _handler;

    public PoiTaskHandlerTests()
    {
        _handler = new PoiTaskHandler(_patientListGateway.Object, _censusGateway.Object, _snapshots.Object);
    }

    [Fact]
    public void ListKeys_AreTheSixEpicSlots()
    {
        PoiTaskHandler.ListKeys.Should().HaveCount(6).And.Contain("admit-lt-24");
    }

    [Fact]
    public void Evaluate_SixValidIdsAndAFrequency_IsComplete()
    {
        _handler.Evaluate(Json(Values())).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_MissingId_IsIncomplete()
    {
        var ids = Ids();
        ids[PoiTaskHandler.ListKeys[2]] = " ";

        var evaluation = _handler.Evaluate(Json(Values(ids)));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_MalformedId_IsInvalid()
    {
        var ids = Ids();
        ids[PoiTaskHandler.ListKeys[0]] = "not a fhir id!";

        _handler.Evaluate(Json(Values(ids))).Errors.Should().ContainKey($"patientListIds.{PoiTaskHandler.ListKeys[0]}")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidFhirId);
    }

    [Theory]
    [InlineData(64, OnboardingTaskErrorCodes.InvalidFhirId)]
    [InlineData(65, OnboardingTaskErrorCodes.TooLong)]
    public void Evaluate_IdAtOrPastTheLimit_ReportsOneCode(int length, string code)
    {
        var ids = Ids();
        ids[PoiTaskHandler.ListKeys[0]] = new string('a', length - 1) + "_";

        _handler.Evaluate(Json(Values(ids))).Errors[$"patientListIds.{PoiTaskHandler.ListKeys[0]}"].Should().Equal(code);
    }

    [Fact]
    public void Evaluate_SameIdInTwoSlots_IsInvalidOnTheLaterSlot()
    {
        var ids = Ids();
        ids[PoiTaskHandler.ListKeys[3]] = ids[PoiTaskHandler.ListKeys[1]];

        _handler.Evaluate(Json(Values(ids))).Errors.Should().ContainKey($"patientListIds.{PoiTaskHandler.ListKeys[3]}")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.DuplicateRow);
    }

    [Fact]
    public void Evaluate_UnknownSlot_IsInvalid()
    {
        var ids = Ids();
        ids["admit-forever"] = "abc";

        _handler.Evaluate(Json(Values(ids))).Errors.Should().ContainKey("patientListIds.admit-forever");
    }

    [Theory]
    [InlineData("PT0H4M", OnboardingTaskErrorCodes.OutOfRange)]
    [InlineData("PT24H1M", OnboardingTaskErrorCodes.OutOfRange)]
    [InlineData("every hour", OnboardingTaskErrorCodes.InvalidDuration)]
    public void Evaluate_BadFrequency_IsInvalid(string frequency, string expectedCode)
    {
        _handler.Evaluate(Json(Values(frequency: frequency))).Errors.Should().ContainKey("acquisitionFrequency")
            .WhoseValue.Should().Equal(expectedCode);
    }

    [Fact]
    public void Hash_ComparesFrequencyAsMinutes()
    {
        _handler.Evaluate(Json(Values(frequency: "PT1H0M"))).DataHash
            .Should().Be(_handler.Evaluate(Json(Values(frequency: "PT0H60M"))).DataHash);
    }

    [Fact]
    public void CompleteListIds_NullUntilEverySlotIsFilled()
    {
        PoiTaskHandler.CompleteListIds(Values()).Should().HaveCount(6);

        var ids = Ids();
        ids.Remove(PoiTaskHandler.ListKeys[5]);
        PoiTaskHandler.CompleteListIds(Values(ids)).Should().BeNull();
    }

    [Fact]
    public async Task WriteToLink_WritesFrequencyAndAllSixIds()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Values(frequency: " PT0H15M "))));

        _censusGateway.Verify(g => g.SaveAcquisitionFrequencyAsync(TaskRows.FacilityId, "PT0H15M", It.IsAny<CancellationToken>()));
        _patientListGateway.Verify(g => g.SaveConfigurationAsync(TaskRows.FacilityId,
            It.Is<IReadOnlyDictionary<string, string>>(ids => ids.Count == 6), It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task WriteToLink_DropsTheCensusSnapshot_BecauseTheIdsChanged()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Values())));

        _snapshots.Verify(s => s.Evict(TaskRows.FacilityId), Times.Once);
    }

    private static Dictionary<string, string?> Ids() =>
        PoiTaskHandler.ListKeys.Select((key, index) => (key, id: $"list-{index}"))
            .ToDictionary(pair => pair.key, pair => (string?)pair.id);

    private static PoiTaskValues Values(Dictionary<string, string?>? ids = null, string frequency = "PT0H15M") => new()
    {
        PatientListIds = ids ?? Ids(),
        AcquisitionFrequency = frequency
    };

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

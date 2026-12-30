using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.PatientsOfInterest;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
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
    private readonly Mock<ISftpConfigurationGateway> _sftpGateway = new();
    private readonly Mock<IFacilityGateway> _facilityGateway = new();
    private readonly PoiTaskHandler _handler;

    public PoiTaskHandlerTests()
    {
        _handler = new PoiTaskHandler(_patientListGateway.Object, _sftpGateway.Object, _censusGateway.Object,
            _snapshots.Object, _facilityGateway.Object);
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

    [Fact]
    public void Evaluate_CernerWithHostPortAndFrequency_IsComplete()
    {
        _handler.Evaluate(Json(Cerner())).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_Cerner_IgnoresTheEpicListIds()
    {
        var evaluation = _handler.Evaluate(Json(Cerner() with { PatientListIds = new Dictionary<string, string?> { ["admit-forever"] = "x" } }));

        evaluation.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_CernerWithoutAHostOrPort_IsIncompleteNotInvalid()
    {
        var evaluation = _handler.Evaluate(Json(Cerner() with { SftpHost = " ", SftpPort = null }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Theory]
    [InlineData("sftp://files.example.org")]
    [InlineData("files.example.org/census")]
    [InlineData("files example")]
    [InlineData("files.example.org:22")]
    public void Evaluate_CernerHostWithASchemeOrPath_IsInvalid(string host)
    {
        _handler.Evaluate(Json(Cerner() with { SftpHost = host })).Errors.Should().ContainKey("sftpHost")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidFormat);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void Evaluate_CernerPortOutOfRange_IsInvalid(int port)
    {
        _handler.Evaluate(Json(Cerner() with { SftpPort = port })).Errors.Should().ContainKey("sftpPort")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.OutOfRange);
    }

    [Fact]
    public void Evaluate_CernerDirectoryNotStartingWithASlash_IsInvalid()
    {
        _handler.Evaluate(Json(Cerner() with { SftpRemoteDirectory = "data" })).Errors.Should().ContainKey("sftpRemoteDirectory")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidFormat);
    }

    [Fact]
    public void Evaluate_CernerBlankDirectory_IsComplete()
    {
        _handler.Evaluate(Json(Cerner() with { SftpRemoteDirectory = " " })).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_CernerBadFrequency_IsInvalid()
    {
        _handler.Evaluate(Json(Cerner() with { AcquisitionFrequency = "PT0H4M" })).Errors.Should().ContainKey("acquisitionFrequency");
    }

    [Fact]
    public void Hash_CernerTreatsBlankDirectoryAndUnsetRemoveFilesAsTheirDefaults()
    {
        _handler.Evaluate(Json(Cerner() with { SftpRemoteDirectory = null, RemoveFilesAfterProcessing = null })).DataHash
            .Should().Be(_handler.Evaluate(Json(Cerner() with { SftpRemoteDirectory = "/", RemoveFilesAfterProcessing = true })).DataHash);
    }

    [Fact]
    public void Hash_CernerComparesTheHostIgnoringCase()
    {
        _handler.Evaluate(Json(Cerner() with { SftpHost = "FILES.example.org" })).DataHash
            .Should().Be(_handler.Evaluate(Json(Cerner())).DataHash);
    }

    [Fact]
    public void Hash_ChangesWhenTheCernerPortChanges()
    {
        _handler.Evaluate(Json(Cerner() with { SftpPort = 2222 })).DataHash
            .Should().NotBe(_handler.Evaluate(Json(Cerner())).DataHash);
    }

    [Fact]
    public async Task WriteToLink_Cerner_SavesTheSftpLocationAndDropsTheFhirListConfiguration()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Cerner() with { SftpHost = " files.example.org ", SftpRemoteDirectory = null })));

        _patientListGateway.Verify(g => g.DeleteConfigurationIfExistsAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()), Times.Once);
        _sftpGateway.Verify(g => g.SaveConfigurationAsync(TaskRows.FacilityId,
            It.Is<SftpConfig>(c => c.Host == "files.example.org" && c.Port == 22 && c.RemoteDirectory == "/" &&
                                   c.RemoveAfterProcessing && c.Username == null && c.Password == null),
            It.IsAny<CancellationToken>()), Times.Once);
        _censusGateway.Verify(g => g.SaveAcquisitionFrequencyAsync(TaskRows.FacilityId, "PT0H15M", It.IsAny<CancellationToken>()), Times.Once);
        _patientListGateway.Verify(g => g.SaveConfigurationAsync(It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>>(), It.IsAny<CancellationToken>()), Times.Never);
        _sftpGateway.Verify(g => g.SaveCredentialsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveSftpLocation_WithCredentials_SavesThemAfterTheConfiguration()
    {
        var calls = new List<string>();
        _patientListGateway.Setup(g => g.DeleteConfigurationIfExistsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("delete-fhir-lists")).Returns(Task.CompletedTask);
        _sftpGateway.Setup(g => g.SaveConfigurationAsync(It.IsAny<string>(), It.IsAny<SftpConfig>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("config")).Returns(Task.CompletedTask);
        _sftpGateway.Setup(g => g.SaveCredentialsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("credentials")).Returns(Task.CompletedTask);

        await _handler.SaveSftpLocationAsync(TaskRows.FacilityId, Cerner(),
            new SftpCredentialsRequest { Username = "svc-link", Password = " p ss " }, CancellationToken.None);

        calls.Should().Equal("delete-fhir-lists", "config", "credentials");
        _sftpGateway.Verify(g => g.SaveCredentialsAsync(TaskRows.FacilityId, "svc-link", " p ss ", It.IsAny<CancellationToken>()), Times.Once);
        _sftpGateway.Verify(g => g.SaveConfigurationAsync(TaskRows.FacilityId,
            It.Is<SftpConfig>(c => c.Username == null && c.Password == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveSftpLocation_WithoutCredentials_LeavesTheSavedOnesAlone()
    {
        await _handler.SaveSftpLocationAsync(TaskRows.FacilityId, Cerner(), credentials: null, CancellationToken.None);

        _sftpGateway.Verify(g => g.SaveConfigurationAsync(TaskRows.FacilityId, It.IsAny<SftpConfig>(), It.IsAny<CancellationToken>()), Times.Once);
        _sftpGateway.Verify(g => g.SaveCredentialsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveSftpLocation_WhenTheConfigurationFails_NeverSendsTheCredentials()
    {
        _sftpGateway.Setup(g => g.SaveConfigurationAsync(It.IsAny<string>(), It.IsAny<SftpConfig>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Data Acquisition refused the configuration."));

        var act = () => _handler.SaveSftpLocationAsync(TaskRows.FacilityId, Cerner(),
            new SftpCredentialsRequest { Username = "u", Password = "p" }, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _sftpGateway.Verify(g => g.SaveCredentialsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task WriteToLink_Epic_DoesNotTouchTheSftpConfiguration()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Values())));

        _sftpGateway.Verify(g => g.SaveConfigurationAsync(It.IsAny<string>(), It.IsAny<SftpConfig>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReadFromLink_Cerner_ReturnsTheSavedSftpLocationAndFrequency()
    {
        _facilityGateway.Setup(g => g.GetAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacilityInfo { FacilityId = TaskRows.FacilityId, Vendor = EhrVendor.Cerner });
        _sftpGateway.Setup(g => g.GetConfigurationAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SftpConfig { Host = "files.example.org", Port = 2222, RemoteDirectory = "/census", RemoveAfterProcessing = false });
        _censusGateway.Setup(g => g.GetAcquisitionFrequencyAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>())).ReturnsAsync("PT0H30M");

        var evaluation = await _handler.ReadFromLinkAsync(TaskRows.FacilityId, OnboardingTaskWorkflow.Empty);

        evaluation.Values.Should().BeEquivalentTo(new PoiTaskValues
        {
            Vendor = EhrVendor.Cerner,
            SftpHost = "files.example.org",
            SftpPort = 2222,
            SftpRemoteDirectory = "/census",
            RemoveFilesAfterProcessing = false,
            AcquisitionFrequency = "PT0H30M"
        });
        _patientListGateway.Verify(g => g.GetConfigurationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ReadFromLink_Cerner_WithNoSftpConfigurationYet_ReturnsEmptyValues()
    {
        _facilityGateway.Setup(g => g.GetAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FacilityInfo { FacilityId = TaskRows.FacilityId, Vendor = EhrVendor.Cerner });

        var evaluation = await _handler.ReadFromLinkAsync(TaskRows.FacilityId, OnboardingTaskWorkflow.Empty);

        evaluation.IsComplete.Should().BeFalse();
        ((PoiTaskValues)evaluation.Values).SftpHost.Should().BeNull();
    }

    private static PoiTaskValues Cerner() => new()
    {
        Vendor = EhrVendor.Cerner,
        SftpHost = "files.example.org",
        SftpPort = 22,
        SftpRemoteDirectory = "/census",
        RemoveFilesAfterProcessing = true,
        AcquisitionFrequency = "PT0H15M"
    };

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

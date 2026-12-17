using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.FacilityAdministration;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class ServerTaskHandlerTests
{
    private static readonly ServerTaskValues Complete = new()
    {
        FhirServerBaseUrl = "https://fhir.stmarys.org/r4",
        MaxConcurrentRequests = 4,
        MaxRetries = 3,
        LagDuration = "P1DT2H",
        AuthAcknowledged = true
    };

    private readonly Mock<IFacilityAdministrationService> _facilityAdministration = new();
    private readonly Mock<IFhirConfigurationGateway> _fhirGateway = new();
    private readonly Mock<IQueryDispatchGateway> _queryDispatchGateway = new();
    private readonly ServerTaskHandler _handler;

    public ServerTaskHandlerTests()
    {
        _handler = new ServerTaskHandler(_facilityAdministration.Object, _fhirGateway.Object, _queryDispatchGateway.Object);
    }

    [Fact]
    public void Evaluate_AllRequiredValuesAndTick_IsComplete()
    {
        var evaluation = _handler.Evaluate(Json(Complete));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_WithoutMaxRetries_IsComplete()
    {
        var evaluation = _handler.Evaluate(Json(Complete with { MaxRetries = null }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Evaluate_UrlOnly_IsIncompleteNotInvalid()
    {
        var evaluation = _handler.Evaluate(Json(new ServerTaskValues { FhirServerBaseUrl = "https://fhir.stmarys.org/r4" }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Theory]
    [InlineData("fhir.stmarys/r4")]
    [InlineData("ftp://fhir.stmarys.org")]
    [InlineData("https://localhostish")]
    public void Evaluate_MalformedUrl_IsInvalidOnTheField(string url)
    {
        var evaluation = _handler.Evaluate(Json(Complete with { FhirServerBaseUrl = url }));

        evaluation.Errors.Should().ContainKey("fhirServerBaseUrl")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidUrl);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void Evaluate_ConcurrencyOutOfRange_IsInvalid(int value)
    {
        _handler.Evaluate(Json(Complete with { MaxConcurrentRequests = value }))
            .Errors.Should().ContainKey("maxConcurrentRequests");
    }

    [Fact]
    public void Evaluate_WithoutTheItTick_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(Complete with { AuthAcknowledged = null }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_OnePullTimeOnly_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(Complete with { MinAcquisitionPullTime = "01:00" }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void Evaluate_PullWindowBackwards_IsInvalid()
    {
        _handler.Evaluate(Json(Complete with { MinAcquisitionPullTime = "05:00", MaxAcquisitionPullTime = "01:00" }))
            .Errors.Should().ContainKey("maxAcquisitionPullTime")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.PullTimeOrder);
    }

    [Theory]
    [InlineData("two days", OnboardingTaskErrorCodes.InvalidDuration)]
    [InlineData("P61D", OnboardingTaskErrorCodes.OutOfRange)]
    public void Evaluate_BadLag_IsInvalid(string lag, string expectedCode)
    {
        _handler.Evaluate(Json(Complete with { LagDuration = lag }))
            .Errors.Should().ContainKey("lagDuration").WhoseValue.Should().Equal(expectedCode);
    }

    [Fact]
    public void Evaluate_BodyThatIsNotAnObject_IsInvalidFormat()
    {
        _handler.Evaluate(JsonDocument.Parse("[1,2]").RootElement)
            .Errors.Should().ContainKey("$").WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidFormat);
    }

    // Trimming whitespace, re-spelling the same lag and ticking the box change nothing that was
    // tested, so they must not change the hash.
    [Fact]
    public void Hash_IgnoresWhitespaceLagSpellingAndTheTick()
    {
        var baseline = _handler.Evaluate(Json(Complete)).DataHash;

        _handler.Evaluate(Json(Complete with { FhirServerBaseUrl = "  https://fhir.stmarys.org/r4 " })).DataHash.Should().Be(baseline);
        _handler.Evaluate(Json(Complete with { LagDuration = "PT26H" })).DataHash.Should().Be(baseline);
        _handler.Evaluate(Json(Complete with { AuthAcknowledged = false })).DataHash.Should().Be(baseline);
        _handler.Evaluate(Json(Complete with { MaxRetries = 5 })).DataHash.Should().NotBe(baseline);
    }

    [Fact]
    public void Hash_TreatsEmptyRetriesAndLagAsTheZeroWrittenToLink()
    {
        // Link stores what WriteToLink sends (0 and PT0S), and a Complete task is read back from Link,
        // so empty values must hash the same as the zeros or an unchanged re-test counts as an edit.
        _handler.Evaluate(Json(Complete with { MaxRetries = null, LagDuration = null })).DataHash
            .Should().Be(_handler.Evaluate(Json(Complete with { MaxRetries = 0, LagDuration = "PT0S" })).DataHash);
    }

    [Fact]
    public async Task ReadFromLink_OverlaysTheTickFromTheWorkflow()
    {
        _fhirGateway.Setup(g => g.GetAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FhirSection { FhirServerBaseUrl = Complete.FhirServerBaseUrl, MaxConcurrentRequests = 4, MaxRetries = 3 });
        _queryDispatchGateway.Setup(g => g.GetLagDurationAsync(TaskRows.FacilityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync("P1DT2H");

        var evaluation = await _handler.ReadFromLinkAsync(TaskRows.FacilityId, new OnboardingTaskWorkflow { AuthAcknowledged = true });

        evaluation.IsComplete.Should().BeTrue();
        evaluation.DataHash.Should().Be(_handler.Evaluate(Json(Complete)).DataHash);
    }

    [Fact]
    public async Task WriteToLink_SendsTrimmedValuesAndSplitsTheLag()
    {
        UpdateFhirServerInfoRequest? sent = null;
        _facilityAdministration
            .Setup(s => s.UpdateFhirServerInfoAsync(TaskRows.FacilityId, It.IsAny<UpdateFhirServerInfoRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, UpdateFhirServerInfoRequest, CancellationToken>((_, request, _) => sent = request)
            .ReturnsAsync(new FhirServerInfoResponse());

        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Complete with { FhirServerBaseUrl = " https://fhir.stmarys.org/r4 " })));

        sent.Should().NotBeNull();
        sent!.FhirServerBaseUrl.Should().Be("https://fhir.stmarys.org/r4");
        sent.LagDays.Should().Be(1);
        sent.LagHours.Should().Be(2);
        sent.MinAcquisitionPullTime.Should().BeEmpty();
    }

    [Fact]
    public async Task WriteToLink_WithoutMaxRetries_SendsZero()
    {
        UpdateFhirServerInfoRequest? sent = null;
        _facilityAdministration
            .Setup(s => s.UpdateFhirServerInfoAsync(TaskRows.FacilityId, It.IsAny<UpdateFhirServerInfoRequest>(), It.IsAny<CancellationToken>()))
            .Callback<string, UpdateFhirServerInfoRequest, CancellationToken>((_, request, _) => sent = request)
            .ReturnsAsync(new FhirServerInfoResponse());

        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Complete with { MaxRetries = null })));

        sent!.MaxRetries.Should().Be(0);
    }

    [Fact]
    public async Task WriteToLink_TenantHasNoFacility_ThrowsStateException()
    {
        _facilityAdministration
            .Setup(s => s.UpdateFhirServerInfoAsync(TaskRows.FacilityId, It.IsAny<UpdateFhirServerInfoRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FhirServerInfoResponse?)null);

        var act = () => _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Complete)));

        (await act.Should().ThrowAsync<OnboardingTaskStateException>())
            .Which.ErrorCode.Should().Be(OnboardingTaskErrorCodes.FacilityNotRegistered);
    }

    [Fact]
    public void CaptureWorkflowFields_StoresTheTick()
    {
        var workflow = _handler.CaptureWorkflowFields(_handler.Evaluate(Json(Complete)), OnboardingTaskWorkflow.Empty);

        workflow.AuthAcknowledged.Should().BeTrue();
    }

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

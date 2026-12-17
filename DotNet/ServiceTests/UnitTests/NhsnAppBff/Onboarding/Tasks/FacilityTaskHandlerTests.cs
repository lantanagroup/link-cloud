using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Reference;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class FacilityTaskHandlerTests
{
    private const string Chicago = "America/Chicago";

    private static readonly FacilityTaskValues Complete = new()
    {
        TimeZone = Chicago,
        Vendor = EhrVendor.Epic,
        ReportingPlanAcknowledged = true
    };

    private readonly Mock<IFacilityGateway> _facilityGateway = new();
    private readonly Mock<INhsnUserContext> _userContext = new();
    private readonly FacilityTaskHandler _handler;

    public FacilityTaskHandlerTests()
    {
        var referenceData = new Mock<IReferenceDataService>();
        referenceData.Setup(r => r.GetTimezones()).Returns([new TimezoneResponse { Id = Chicago, DisplayName = "Central" }]);
        _userContext.SetupGet(u => u.FacilityName).Returns("St Mary's");

        _handler = new FacilityTaskHandler(_facilityGateway.Object, referenceData.Object, _userContext.Object);
    }

    [Fact]
    public void TimeZoneVendorAndAcknowledgement_IsComplete()
    {
        _handler.Evaluate(Json(Complete)).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void UnknownTimeZone_IsInvalid()
    {
        _handler.Evaluate(Json(Complete with { TimeZone = "Mars/Olympus" }))
            .Errors.Should().ContainKey("timeZone").WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
    }

    [Fact]
    public void PlanNotAcknowledged_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(Complete with { ReportingPlanAcknowledged = false }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void UnknownVendorName_IsInvalidFormat()
    {
        var body = JsonDocument.Parse("{\"timeZone\":\"America/Chicago\",\"vendor\":\"Meditech\"}").RootElement;

        _handler.Evaluate(body).Errors.Should().ContainKey("$");
    }

    // The vendor endpoint owns what a vendor change resets, so the task's hash must not see it.
    [Fact]
    public void Hash_IgnoresTheVendor()
    {
        _handler.Evaluate(Json(Complete with { Vendor = EhrVendor.Cerner })).DataHash
            .Should().Be(_handler.Evaluate(Json(Complete)).DataHash);
    }

    [Fact]
    public async Task WriteToLink_WritesTenantWithTheTokensFacilityName()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Complete)));

        _facilityGateway.Verify(g => g.SaveAsync(
            It.Is<FacilityInfo>(info => info.FacilityId == TaskRows.FacilityId && info.FacilityName == "St Mary's" &&
                                        info.TimeZone == Chicago && info.Vendor == EhrVendor.Epic),
            It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task WriteToLink_WithARenamedFacility_WritesTheStoredName()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(Complete with { FacilityName = "St Mary's North" })));

        _facilityGateway.Verify(g => g.SaveAsync(
            It.Is<FacilityInfo>(info => info.FacilityName == "St Mary's North"),
            It.IsAny<CancellationToken>()));
    }

    [Fact]
    public void Hash_IgnoresTheFacilityName()
    {
        _handler.Evaluate(Json(Complete with { FacilityName = "St Mary's North" })).DataHash
            .Should().Be(_handler.Evaluate(Json(Complete)).DataHash);
    }

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

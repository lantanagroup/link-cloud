using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class IdentityTaskHandlerTests
{
    private readonly Mock<IOrganizationLocationConfigurationGateway> _gateway = new();
    private readonly IdentityTaskHandler _handler;

    public IdentityTaskHandlerTests()
    {
        _handler = new IdentityTaskHandler(_gateway.Object, NullLogger<IdentityTaskHandler>.Instance);
    }

    [Fact]
    public void Unanswered_IsIncomplete()
    {
        _handler.Evaluate(Json(new IdentityTaskValues())).IsComplete.Should().BeFalse();
    }

    [Fact]
    public void AnsweredNo_IsCompleteWhateverTheRowsHold()
    {
        var values = new IdentityTaskValues { HasMultipleFacilities = false, Method = "bogus", ManagingOrganizationIds = [" "] };

        _handler.Evaluate(Json(values)).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void AnsweredYesWithoutMethod_IsIncomplete()
    {
        var evaluation = _handler.Evaluate(Json(new IdentityTaskValues { HasMultipleFacilities = true }));

        evaluation.IsInvalid.Should().BeFalse();
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void UnknownMethod_IsInvalid()
    {
        _handler.Evaluate(Json(new IdentityTaskValues { HasMultipleFacilities = true, Method = "by-zip-code" }))
            .Errors.Should().ContainKey("method").WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
    }

    [Fact]
    public void OrgIdRows_MalformedAndRepeated_AreInvalid()
    {
        var evaluation = _handler.Evaluate(Json(new IdentityTaskValues
        {
            HasMultipleFacilities = true,
            Method = IdentityTaskHandler.ManagingOrgMethod,
            ManagingOrganizationIds = ["org-1", "bad id!", "ORG-1"]
        }));

        evaluation.Errors.Should().ContainKey("managingOrganizationIds[1]");
        evaluation.Errors.Should().ContainKey("managingOrganizationIds[2]")
            .WhoseValue.Should().Equal(OnboardingTaskErrorCodes.DuplicateRow);
    }

    [Fact]
    public void CustomFhirPath_Filled_IsComplete()
    {
        _handler.Evaluate(Json(new IdentityTaskValues
        {
            HasMultipleFacilities = true,
            Method = IdentityTaskHandler.CustomFhirPathMethod,
            CustomFhirPath = "Location.identifier.exists()"
        })).IsComplete.Should().BeTrue();
    }

    [Fact]
    public void Hash_IgnoresRowsOfMethodsNotChosen()
    {
        var chosen = new IdentityTaskValues
        {
            HasMultipleFacilities = true,
            Method = IdentityTaskHandler.CustomFhirPathMethod,
            CustomFhirPath = "Location.identifier.exists()"
        };

        _handler.Evaluate(Json(chosen with { ManagingOrganizationIds = ["org-9"] })).DataHash
            .Should().Be(_handler.Evaluate(Json(chosen)).DataHash);
    }

    [Fact]
    public async Task WriteToLink_AnsweredNo_WritesNothing()
    {
        await _handler.WriteToLinkAsync(TaskRows.FacilityId, _handler.Evaluate(Json(new IdentityTaskValues { HasMultipleFacilities = false })));

        _gateway.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task WriteToLink_RejectedFhirPath_BecomesAFieldError()
    {
        _gateway.Setup(g => g.SaveAsync(It.IsAny<OrganizationLocationConfigurationSave>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LinkServiceException("DataAcquisition", "SaveAsync", StatusCodes.Status400BadRequest, null, "{}", "http://da"));

        var evaluation = _handler.Evaluate(Json(new IdentityTaskValues
        {
            HasMultipleFacilities = true,
            Method = IdentityTaskHandler.CustomFhirPathMethod,
            CustomFhirPath = "Location.(("
        }));

        var act = () => _handler.WriteToLinkAsync(TaskRows.FacilityId, evaluation);

        var thrown = await act.Should().ThrowAsync<OnboardingTaskValidationException>();
        thrown.Which.Task.Should().Be(OnboardingTaskKey.Identity);
        thrown.Which.Errors.Should().ContainKey("customFhirPath");
    }

    [Fact]
    public async Task WriteToLink_OtherLinkFailures_StillPropagate()
    {
        _gateway.Setup(g => g.SaveAsync(It.IsAny<OrganizationLocationConfigurationSave>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new LinkServiceException("DataAcquisition", "SaveAsync", StatusCodes.Status503ServiceUnavailable, null, "{}", "http://da"));

        var evaluation = _handler.Evaluate(Json(new IdentityTaskValues
        {
            HasMultipleFacilities = true,
            Method = IdentityTaskHandler.ManagingOrgMethod,
            ManagingOrganizationIds = ["org-1"]
        }));

        var act = () => _handler.WriteToLinkAsync(TaskRows.FacilityId, evaluation);

        await act.Should().ThrowAsync<LinkServiceException>();
    }

    private static JsonElement Json<T>(T values) => JsonSerializer.SerializeToElement(values, OnboardingTaskJson.Options);
}

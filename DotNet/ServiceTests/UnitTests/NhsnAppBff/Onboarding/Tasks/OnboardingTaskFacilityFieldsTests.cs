using System.Text.Json;
using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Infrastructure;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Models.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks.Handlers;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using Moq;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class OnboardingTaskFacilityFieldsTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void WithVendor_ReplacesAVendorTheClientSent_AnyCasing()
    {
        var result = OnboardingTaskFacilityFields.WithVendor(Parse("""{"Vendor":"Epic","sftpHost":"h"}"""), EhrVendor.Cerner);

        result.GetProperty("vendor").GetString().Should().Be("Cerner");
        result.EnumerateObject().Count(p => p.Name.Equals("vendor", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
        result.GetProperty("sftpHost").GetString().Should().Be("h");
    }

    [Fact]
    public void WithVendor_NoVendorYet_RemovesWhatTheClientSent()
    {
        OnboardingTaskFacilityFields.WithVendor(Parse("""{"vendor":"Cerner"}"""), null).TryGetProperty("vendor", out _).Should().BeFalse();
    }

    [Fact]
    public void WithVendor_ANonObject_IsLeftForTheHandlerToRefuse()
    {
        OnboardingTaskFacilityFields.WithVendor(Parse("[1]"), EhrVendor.Epic).ValueKind.Should().Be(JsonValueKind.Array);
    }

    [Fact]
    public void WithFacilityFields_ReplacesTheVendorAndNameTheClientSent()
    {
        var facility = new NhsnFacility { FacilityId = "f1", Vendor = EhrVendor.Epic, FacilityName = "General" };

        var result = OnboardingTaskFacilityFields.WithFacilityFields(
            Parse("""{"Vendor":"Cerner","FACILITYNAME":"Other","timeZone":"UTC"}"""), facility);

        result.GetProperty("vendor").GetString().Should().Be("Epic");
        result.GetProperty("facilityName").GetString().Should().Be("General");
        result.GetProperty("timeZone").GetString().Should().Be("UTC");
        result.EnumerateObject().Should().HaveCount(3);
    }

    [Fact]
    public void EvaluateDraft_Poi_UsesTheCurrentVendorNotTheOneInTheDraft()
    {
        var handler = new PoiTaskHandler(Mock.Of<IPatientListGateway>(), Mock.Of<ISftpConfigurationGateway>(),
            Mock.Of<ICensusConfigurationGateway>(), Mock.Of<ICensusSnapshotService>(), Mock.Of<IFacilityGateway>());
        const string epicDraft = """{"vendor":"Epic","acquisitionFrequency":"PT0H15M"}""";

        var evaluation = OnboardingTaskFacilityFields.EvaluateDraft(handler, epicDraft, EhrVendor.Cerner);

        ((PoiTaskValues)evaluation.Values).Vendor.Should().Be(EhrVendor.Cerner);
        evaluation.IsComplete.Should().BeFalse();
    }

    [Fact]
    public void EvaluateDraft_Poi_CorruptDraft_IsInvalidNotAnException()
    {
        var handler = new PoiTaskHandler(Mock.Of<IPatientListGateway>(), Mock.Of<ISftpConfigurationGateway>(),
            Mock.Of<ICensusConfigurationGateway>(), Mock.Of<ICensusSnapshotService>(), Mock.Of<IFacilityGateway>());

        OnboardingTaskFacilityFields.EvaluateDraft(handler, "{not json", EhrVendor.Cerner).IsInvalid.Should().BeTrue();
    }
}

[Trait("Category", "UnitTests")]
public class FieldValidationRulesSftpDirectoryTests
{
    [Theory]
    [InlineData("/", true)]
    [InlineData("/data/census", true)]
    [InlineData("data", false)]
    [InlineData("./data", false)]
    public void IsValidSftpRemoteDirectory_RequiresAnAbsolutePath(string value, bool expected)
    {
        FieldValidationRules.IsValidSftpRemoteDirectory(value).Should().Be(expected);
    }
}

[Trait("Category", "UnitTests")]
public class FieldValidationRulesSftpCredentialTests
{
    [Theory]
    [InlineData("svc-link", true)]
    [InlineData(" p ss ", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void IsValidSftpCredential_NeedsSomethingBesidesWhitespace(string? value, bool expected)
    {
        FieldValidationRules.IsValidSftpCredential(value).Should().Be(expected);
    }

    [Fact]
    public void IsValidSftpCredential_StopsAtTheLimit()
    {
        FieldValidationRules.IsValidSftpCredential(new string('a', FieldValidationRules.MaxSftpCredentialLength)).Should().BeTrue();
        FieldValidationRules.IsValidSftpCredential(new string('a', FieldValidationRules.MaxSftpCredentialLength + 1)).Should().BeFalse();
    }
}

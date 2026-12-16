using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

namespace UnitTests.NhsnAppBff.Onboarding;

// The same accept and reject lists are in the UI's tasks/rules.test.ts (isValidFhirServerUrl), so the
// two rules are checked against the same cases.
[Trait("Category", "UnitTests")]
public class FieldValidationRulesUrlTests
{
    [Theory]
    [InlineData("https://fhir.example.org")]
    [InlineData("http://fhir.example.org/r4")]
    [InlineData("http://localhost:8080/fhir")]
    [InlineData("http://10.0.0.5/fhir")]
    [InlineData("http://[::1]:8080/fhir")]
    [InlineData("http://[::1]:8080/")]
    [InlineData("https://[::1]")]
    [InlineData("https://fhir.example.org./r4")]
    [InlineData("http://fhir.example.org.")]
    [InlineData("https://user@fhir.example.org/r4")]
    [InlineData("https://fhir.example.org:8443/r4?x=1#f")]
    [InlineData("https://FHIR.Example.ORG/R4")]
    [InlineData("HTTPS://fhir.example.org")]
    public void IsValidFhirServerUrl_ValidUrl_ReturnsTrue(string url)
    {
        FieldValidationRules.IsValidFhirServerUrl(url).Should().BeTrue();
    }

    [Theory]
    [InlineData("fhir.example.org")]
    [InlineData("ftp://fhir.example.org")]
    [InlineData("https://fhir")]
    [InlineData("https://fhir..example.org")]
    [InlineData("https://fhir.example.org/a b")]
    [InlineData("https://fhir.example.org/<x>")]
    [InlineData("https://fhir.example.org/{r4}")]
    [InlineData("https://fhir.example.org/[x]")]
    [InlineData("https://fhir.example.org/\tr4")]
    [InlineData("https://fhir.example.org/%zz")]
    [InlineData("https:fhir.example.org")]
    [InlineData("")]
    [InlineData(null)]
    public void IsValidFhirServerUrl_InvalidUrl_ReturnsFalse(string? url)
    {
        FieldValidationRules.IsValidFhirServerUrl(url).Should().BeFalse();
    }
}

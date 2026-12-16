using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

namespace UnitTests.NhsnAppBff.Onboarding;

// The same accept and reject lists are in the UI's tasks/rules.test.ts (isSafeDisplayText), so the
// two rules are checked against the same cases.
[Trait("Category", "UnitTests")]
public class FieldValidationRulesDisplayTextTests
{
    [Theory]
    [InlineData("St Mary's Hospital")]
    [InlineData("Mercy & Grace Medical Center")]
    [InlineData("Hôpital Saint-Jean (Nord)")]
    [InlineData("Clinic #4 / East Wing, \"Main\"")]
    [InlineData("Hospital 100%")]
    public void IsSafeDisplayText_OrdinaryName_ReturnsTrue(string value)
    {
        FieldValidationRules.IsSafeDisplayText(value).Should().BeTrue();
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("St Mary's <b>North</b>")]
    [InlineData("Greater > Lesser")]
    [InlineData("Line\nBreak")]
    [InlineData("Tab\tName")]
    [InlineData("Null\0Char")]
    [InlineData("Zero​Width")]
    [InlineData("Bidi‮Override")]
    public void IsSafeDisplayText_MarkupControlOrFormatCharacter_ReturnsFalse(string value)
    {
        FieldValidationRules.IsSafeDisplayText(value).Should().BeFalse();
    }
}

using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;

namespace UnitTests.NhsnAppBff.Onboarding.Tasks;

[Trait("Category", "UnitTests")]
public class TaskValidationTests
{
    [Theory]
    [InlineData(CensusReviewAnswer.Valid)]
    [InlineData(CensusReviewAnswer.DoesNotMatch)]
    [InlineData(CensusReviewAnswer.NeedsApprover)]
    public void ThrowInvalidOptionException_EveryMember_DoesNotThrow(CensusReviewAnswer answer)
    {
        var act = () => TaskValidation.ThrowInvalidOptionException(OnboardingTaskKey.Poi, OnboardingTaskErrorCodes.AnswerField, answer);

        act.Should().NotThrow();
    }

    [Fact]
    public void ThrowInvalidOptionException_NumberOutsideTheEnum_ThrowsInvalidOptionOnTheField()
    {
        var act = () => TaskValidation.ThrowInvalidOptionException(OnboardingTaskKey.Poi, OnboardingTaskErrorCodes.AnswerField, (CensusReviewAnswer)7);

        var thrown = act.Should().Throw<OnboardingTaskValidationException>().Which;
        thrown.Task.Should().Be(OnboardingTaskKey.Poi);
        thrown.Errors.Should().ContainKey("answer").WhoseValue.Should().Equal(OnboardingTaskErrorCodes.InvalidOption);
    }
}

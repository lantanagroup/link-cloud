using FluentAssertions;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;
using LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;
using LantanaGroup.Link.Nhsn.App.Bff.Presentation.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace UnitTests.NhsnAppBff.Presentation;

// The 404 the task routes send for a {task} that names no task.
[Trait("Category", "UnitTests")]
public class OnboardingTasksEndpointsTests
{
    [Fact]
    public void UnknownTask_IsAProblemDetails404WithItsErrorCode()
    {
        var result = OnboardingTasksEndpoints.UnknownTask();

        var problem = result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        problem.ProblemDetails.Title.Should().Be(OnboardingTaskProblemText.UnknownTaskTitle);
        problem.ProblemDetails.Extensions.Should()
            .ContainKey(OnboardingTaskProblemText.ErrorCodeExtension)
            .WhoseValue.Should().Be(OnboardingTaskErrorCodes.UnknownTask);
    }
}

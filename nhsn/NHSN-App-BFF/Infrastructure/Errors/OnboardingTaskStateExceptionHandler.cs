using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;

// 409 Conflict: the request conflicts with the task's current state (a prerequisite isn't Complete,
// the evidence an action needs is missing). errorCode tells the UI which, so it can show a
// translated message; the English message stays in the logs.
public sealed class OnboardingTaskStateExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;

    public OnboardingTaskStateExceptionHandler(IProblemDetailsService problemDetailsService)
    {
        _problemDetailsService = problemDetailsService;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not OnboardingTaskStateException state)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = state,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = OnboardingTaskProblemText.StateTitle,
                Extensions = { [OnboardingTaskProblemText.ErrorCodeExtension] = state.ErrorCode }
            }
        });
    }
}

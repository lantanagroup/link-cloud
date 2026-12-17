using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;

// 412 Precondition Failed: the If-Match RowVersion no longer names the row. Distinct from the
// write lock's 409, which means "another save is in flight, retry": a retry here would overwrite
// someone else's values, so the auto-save stops and the page offers a reload instead.
public sealed class OnboardingTaskConcurrencyExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;

    public OnboardingTaskConcurrencyExceptionHandler(IProblemDetailsService problemDetailsService)
    {
        _problemDetailsService = problemDetailsService;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not OnboardingTaskConcurrencyException conflict)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status412PreconditionFailed;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = conflict,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status412PreconditionFailed,
                Title = OnboardingTaskProblemText.ConflictTitle,
                Detail = OnboardingTaskProblemText.ConflictDetail
            }
        });
    }
}

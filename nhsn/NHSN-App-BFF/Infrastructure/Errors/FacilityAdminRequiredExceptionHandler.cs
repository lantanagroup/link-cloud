using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;

// 403: authenticated for the facility, but not a FACADMIN, on a route that changes configuration.
// The UI already routes such users away (AccessState.MissingRequiredRole); this is the server-side
// check that doesn't rely on the UI.
public sealed class FacilityAdminRequiredExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;

    public FacilityAdminRequiredExceptionHandler(IProblemDetailsService problemDetailsService)
    {
        _problemDetailsService = problemDetailsService;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not FacilityAdminRequiredException forbidden)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status403Forbidden;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = forbidden,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = OnboardingTaskProblemText.AdminRequiredTitle,
                Detail = OnboardingTaskProblemText.AdminRequiredDetail
            }
        });
    }
}

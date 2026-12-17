using LantanaGroup.Link.Nhsn.App.Bff.Domain.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Errors;

// 422, not 400: the body parsed and is the right shape, but a value in it is in a bad format. The
// auto-save treats 422 as "show the field error and keep the typed value", unlike a 400, which means
// the client sent something it should never send.
public sealed class OnboardingTaskValidationExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;

    public OnboardingTaskValidationExceptionHandler(IProblemDetailsService problemDetailsService)
    {
        _problemDetailsService = problemDetailsService;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not OnboardingTaskValidationException validation)
        {
            return false;
        }

        httpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = validation,
            ProblemDetails = new HttpValidationProblemDetails(validation.Errors.ToDictionary(pair => pair.Key, pair => pair.Value))
            {
                Status = StatusCodes.Status422UnprocessableEntity,
                Title = OnboardingTaskProblemText.InvalidValuesTitle,
                Detail = OnboardingTaskProblemText.InvalidValuesDetail
            }
        });
    }
}

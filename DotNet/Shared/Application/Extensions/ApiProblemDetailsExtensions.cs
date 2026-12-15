using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Diagnostics;

namespace LantanaGroup.Link.Shared.Application.Extensions;

public static class ApiProblemDetailsExtensions
{
    public const string UserFacingErrorKey = "userFacing";
    private const string ServerErrorDetail = "An error occurred in our API. Please use the trace id when requesting assistance.";

    public static IServiceCollection AddApiProblemDetails(this IServiceCollection services, PathString mvcPathPrefix = default)
    {
        services.AddProblemDetails();
        // The framework stops at the first writer that accepts a response. The MVC writer can
        // accept the response and then produce no body when it cannot negotiate a formatter.
        if (!services.Any(service => service.ServiceType == typeof(IProblemDetailsWriter)
            && service.ImplementationType == typeof(ApiJsonProblemDetailsWriter)))
        {
            services.Insert(0, ServiceDescriptor.Singleton<IProblemDetailsWriter, ApiJsonProblemDetailsWriter>());
        }
        services.PostConfigure<Microsoft.AspNetCore.Http.ProblemDetailsOptions>(options =>
        {
            var customize = options.CustomizeProblemDetails;
            options.CustomizeProblemDetails = context =>
            {
                var status = context.ProblemDetails.Status ?? context.HttpContext.Response.StatusCode;
                var userFacing = IsUserFacing(context.ProblemDetails);
                customize?.Invoke(context);
                var problem = context.ProblemDetails;
                problem.Status ??= status;
                ApplyDefaults(context.HttpContext, problem, userFacing || IsUserFacing(problem));
            };
        });
        services.Configure<MvcOptions>(options => options.Filters.Add(new ApiProblemDetailsFilter(mvcPathPrefix)));
        return services;
    }

    public static IApplicationBuilder UseApiProblemDetails(this IApplicationBuilder app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
                ? badRequest.StatusCode
                : StatusCodes.Status500InternalServerError,
            ExceptionHandler = context => WriteProblemAsync(context, context.Response.StatusCode)
        });

        // An empty response can already have Content-Length: 0, such as a proxy or auth response.
        return app.Use(async (context, next) =>
        {
            await next(context);

            var response = context.Response;
            if (!response.HasStarted && IsError(response.StatusCode) && response.ContentLength is null or 0
                && !HasProtocolSpecificErrors(context))
            {
                response.ContentLength = null;
                await WriteProblemAsync(context, response.StatusCode);
            }
        });
    }

    public static RouteGroupBuilder WithApiProblemDetails(this RouteGroupBuilder group)
    {
        return group.AddEndpointFilter(async (context, next) =>
        {
            var result = await next(context);
            var innerResult = result;
            while (innerResult is INestedHttpResult nested)
                innerResult = nested.Result;

            if (innerResult is not (ProblemHttpResult or ValidationProblem)
                && innerResult is IStatusCodeHttpResult { StatusCode: int status } && IsError(status)
                && innerResult is IValueHttpResult valueResult
                && !HasProtocolSpecificErrors(context.HttpContext))
            {
                var problem = valueResult.Value as ProblemDetails ?? CreateProblem(context.HttpContext, status, valueResult.Value);
                problem.Status = status;
                return Results.Problem(problem);
            }

            return result;
        });
    }

    private static bool IsError(int statusCode) => statusCode is >= 400 and <= 599;

    private static bool HasProtocolSpecificErrors(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ISkipStatusCodePagesMetadata>() is not null;

    private static bool IsUserFacing(ProblemDetails problem) =>
        problem.Extensions.TryGetValue(UserFacingErrorKey, out var marker) && marker is true;

    private static Task WriteProblemAsync(HttpContext context, int statusCode) =>
        Results.Problem(CreateProblem(context, statusCode, null)).ExecuteAsync(context);

    private static ProblemDetails CreateProblem(HttpContext context, int statusCode, object? value)
    {
        ProblemDetails problem;
        if (value is SerializableError errors && statusCode == StatusCodes.Status400BadRequest)
        {
            problem = new ProblemDetails { Title = "One or more validation errors occurred." };
            problem.Extensions["errors"] = errors;
        }
        else
        {
            problem = new ProblemDetails { Detail = value as string };
            if (value is not null and not string && statusCode < 500)
                problem.Extensions["error"] = value;
        }

        problem.Status = statusCode;
        ApplyDefaults(context, problem);
        return problem;
    }

    private static void ApplyDefaults(HttpContext context, ProblemDetails problem, bool userFacing = false)
    {
        if (Activity.Current is { IdFormat: ActivityIdFormat.W3C } activity)
            problem.Extensions["traceId"] = activity.TraceId.ToHexString();
        else
            problem.Extensions.TryAdd("traceId", context.TraceIdentifier);
        problem.Extensions.Remove(UserFacingErrorKey);
        if (problem.Status == StatusCodes.Status500InternalServerError
            || context.Response.StatusCode == StatusCodes.Status500InternalServerError)
        {
            if (!userFacing)
                problem.Detail = ServerErrorDetail;
            problem.Extensions.Remove("exception");
        }
    }

    private sealed class ApiProblemDetailsFilter(PathString pathPrefix) : IAlwaysRunResultFilter
    {
        public void OnResultExecuting(ResultExecutingContext context)
        {
            var httpContext = context.HttpContext;
            if (HasProtocolSpecificErrors(httpContext)
                || (pathPrefix.HasValue && !httpContext.Request.Path.StartsWithSegments(pathPrefix)))
                return;

            var (status, value) = context.Result switch
            {
                ObjectResult result => (result.StatusCode ?? (result.Value as ProblemDetails)?.Status, result.Value),
                JsonResult result => (result.StatusCode, result.Value),
                ContentResult result => (result.StatusCode, result.Content),
                _ => (null, null)
            };
            var statusCode = status ?? httpContext.Response.StatusCode;
            if (!IsError(statusCode))
                return;

            if (value is ProblemDetails problem)
            {
                problem.Status = statusCode;
                ApplyDefaults(httpContext, problem, IsUserFacing(problem));
                context.Result = new JsonResult(problem)
                {
                    StatusCode = statusCode,
                    ContentType = "application/problem+json"
                };
            }
            else
            {
                context.Result = new ProblemActionResult(CreateProblem(httpContext, statusCode, value));
            }
        }

        public void OnResultExecuted(ResultExecutedContext context) { }
    }

    private sealed class ProblemActionResult(ProblemDetails problem) : ActionResult
    {
        public override Task ExecuteResultAsync(ActionContext context) =>
            Results.Problem(problem).ExecuteAsync(context.HttpContext);
    }

    private sealed class ApiJsonProblemDetailsWriter(
        IOptions<Microsoft.AspNetCore.Http.ProblemDetailsOptions> options) : IProblemDetailsWriter
    {
        public bool CanWrite(ProblemDetailsContext context) => IsError(context.HttpContext.Response.StatusCode);

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            var httpContext = context.HttpContext;
            context.ProblemDetails.Status ??= httpContext.Response.StatusCode;
            var originalProblem = TypedResults.Problem(context.ProblemDetails).ProblemDetails;
            options.Value.CustomizeProblemDetails?.Invoke(context);
            var problem = context.ProblemDetails;
            if (!ReferenceEquals(problem, originalProblem))
                problem = TypedResults.Problem(problem).ProblemDetails;

            return new ValueTask(httpContext.Response.WriteAsJsonAsync(problem, problem.GetType(),
                options: null, contentType: "application/problem+json", cancellationToken: httpContext.RequestAborted));
        }
    }
}

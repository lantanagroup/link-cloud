namespace LantanaGroup.Link.Nhsn.App.Bff.Infrastructure.Http;

/// <summary>
/// Refuses a request that asks to be treated as a different HTTP method than the one it was sent with.
/// </summary>
public sealed class MethodOverrideRejectionMiddleware
{
    // The BFF never honored these. Refusing them outright keeps a proxy in front of it and the BFF
    // from disagreeing about which method a request is.
    private static readonly string[] OverrideNames =
    [
        "X-HTTP-Method",
        "X-HTTP-Method-Override",
        "X-Method-Override",
        "_method"
    ];

    private readonly RequestDelegate _next;

    public MethodOverrideRejectionMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    /// <summary>
    /// Answers 400 when a header or query parameter carries an override, whatever its value.
    /// </summary>
    public Task InvokeAsync(HttpContext context)
    {
        if (!AsksForOverride(context.Request))
        {
            return _next(context);
        }

        return Results
            .Problem("HTTP method override is not supported.", statusCode: StatusCodes.Status400BadRequest)
            .ExecuteAsync(context);
    }

    private static bool AsksForOverride(HttpRequest request)
    {
        return OverrideNames.Any(name => request.Headers.ContainsKey(name) || request.Query.ContainsKey(name));
    }
}

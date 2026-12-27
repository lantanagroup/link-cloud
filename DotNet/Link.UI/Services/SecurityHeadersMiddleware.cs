using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Link.UI.Services;

/// <summary>
/// Applies defensive HTTP response headers and routes browser 404 responses to the custom NotFound page
/// without altering API or AJAX responses.
/// </summary>
public static class SecurityHeadersMiddleware
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://cdnjs.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net; " +
        "font-src 'self' https://cdn.jsdelivr.net data:; " +
        "img-src 'self' data: blob:; " +
        "connect-src 'self' ws: wss:; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    public const string FrameOptions = "DENY";
    public const string ContentTypeOptions = "nosniff";
    public const string ReferrerPolicy = "strict-origin-when-cross-origin";

    public static IApplicationBuilder UseLinkUiSecurityHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd("Content-Security-Policy", ContentSecurityPolicy);
                headers.TryAdd("X-Frame-Options", FrameOptions);
                headers.TryAdd("X-Content-Type-Options", ContentTypeOptions);
                headers.TryAdd("Referrer-Policy", ReferrerPolicy);
                return Task.CompletedTask;
            });

            await next();
        });
    }

    public static IApplicationBuilder UseLinkUiNotFoundPage(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(async (context, next) =>
        {
            await next();

            if (context.Response.StatusCode != StatusCodes.Status404NotFound
                || context.Response.HasStarted
                || (context.Response.ContentLength.HasValue && context.Response.ContentLength.Value > 0)
                || !string.IsNullOrEmpty(context.Response.ContentType)
                || !IsBrowserNotFoundCandidate(context.Request))
            {
                return;
            }

            var originalPath = context.Request.Path;
            var originalQueryString = context.Request.QueryString;

            context.Features.Set<IStatusCodeReExecuteFeature>(new StatusCodeReExecuteFeature
            {
                OriginalPathBase = context.Request.PathBase.Value ?? string.Empty,
                OriginalPath = originalPath.Value ?? string.Empty,
                OriginalQueryString = originalQueryString.Value
            });

            context.SetEndpoint(null);
            context.Request.Path = "/Home/NotFound";
            context.Request.QueryString = QueryString.Empty;

            try
            {
                await next();
            }
            finally
            {
                context.Request.Path = originalPath;
                context.Request.QueryString = originalQueryString;
            }
        });
    }

    public static bool IsBrowserNotFoundCandidate(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
            return false;

        if (request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
            || request.Path.StartsWithSegments("/Home/NotFound", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (request.Headers.ContainsKey("X-Requested-With"))
            return false;

        var accept = request.Headers.Accept.ToString();
        if (!string.IsNullOrWhiteSpace(accept)
            && accept.Contains("application/json", StringComparison.OrdinalIgnoreCase)
            && !accept.Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }
}
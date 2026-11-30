using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace Link.UI.Auth;

/// <summary>
/// Validates the antiforgery token unless the caller is already authenticated
/// by the ApiBearer scheme. Cookie, browser, and anonymous-mode requests
/// (including when ApiBearer is disabled and the policy allows the caller
/// through) must send the token. The type name matches the CodeQL
/// cs/web/missing-token-validation attribute pattern.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class ValidateAntiForgeryUnlessApiBearerAttribute : Attribute, IAsyncAuthorizationFilter, IOrderedFilter
{
    public int Order => 1000;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (await AuthenticatedByApiBearer(context.HttpContext))
            return;

        var antiforgery = context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>();
        if (!await antiforgery.IsRequestValidAsync(context.HttpContext))
            context.Result = new AntiforgeryValidationFailedResult();
    }

    private static async Task<bool> AuthenticatedByApiBearer(HttpContext httpContext)
    {
        var schemes = httpContext.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
        if (await schemes.GetSchemeAsync(ApiBearerAuthentication.SchemeName) is null)
            return false;

        var result = await httpContext.AuthenticateAsync(ApiBearerAuthentication.SchemeName);
        return result.Succeeded
            && result.Principal?.Identity?.IsAuthenticated == true;
    }
}

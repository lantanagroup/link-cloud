using Link.UI.Models;
using Microsoft.AspNetCore.Http;

namespace Link.UI.Services;

/// <summary>
/// Decides whether a request may enter the MVC shell.
/// RequireBffSession redirects anonymous pages to Admin.BFF login.
/// When that flag is off and anonymous access is off, non-public requests get 503
/// (same posture as Automation.UI behind an authenticating proxy).
/// </summary>
public static class ShellAccessGate
{
    public const string AnonymousBlockedMessage =
        "Link UI is not configured to serve requests anonymously in this environment. " +
        "Set Authentication:EnableAnonymousAccess to true when deploying behind an authenticating proxy, " +
        "or set Authentication:RequireBffSession to true to require an Admin.BFF session.";

    public const string SessionCheckFailedMessage =
        "Link UI could not confirm an Admin.BFF session. " +
        "Confirm ServiceRegistry:AdminBffServiceUrl is reachable and /api/user is available.";

    public const string AutomationForbiddenMessage =
        "Automation is limited to Link administrators.";

    public enum Decision
    {
        Continue,
        Unavailable,
        RedirectToLogin,
        Forbidden
    }

    public static Decision Evaluate(
        bool allowAnonymousAccess,
        bool requireBffSession,
        PathString path,
        AdminBffUser? user,
        out string? message)
    {
        message = null;

        if (requireBffSession)
        {
            if (IsSessionPublic(path))
                return Decision.Continue;

            if (user is null)
            {
                message = SessionCheckFailedMessage;
                return Decision.Unavailable;
            }

            if (!user.IsAuthenticated)
                return Decision.RedirectToLogin;

            if (AutomationSurface.IsAutomationPath(path) && !AutomationAccess.IsOperator(user))
                return Decision.Forbidden;

            return Decision.Continue;
        }

        if (!allowAnonymousAccess && !IsAnonymousPublic(path))
        {
            message = AnonymousBlockedMessage;
            return Decision.Unavailable;
        }

        return Decision.Continue;
    }

    /// <summary>/health and the /api proxy stay up so probes and Admin.BFF login still answer.</summary>
    public static bool IsAnonymousPublic(PathString path) =>
        path.StartsWithSegments("/health") || path.StartsWithSegments("/api");

    /// <summary>
    /// Link.UI routes that Automation.UI served under /api. The Admin.BFF proxy is not one of them.
    /// </summary>
    public static bool IsNativeAutomationApi(PathString path) =>
        path.StartsWithSegments("/api/runs")
        || path.StartsWithSegments("/api/api-health-runs")
        || path.StartsWithSegments("/api/ehr-systems")
        || path.StartsWithSegments("/api/report-batches")
        || path.StartsWithSegments("/api/report-batch-settings");

    /// <summary>
    /// Routes whose controller or action requires ApiBearerPolicy.
    /// Status, results, and the antiforgery start are not in this set.
    /// </summary>
    public static bool IsBearerProtectedApi(PathString path) =>
        path.StartsWithSegments("/api/runs")
        || path.StartsWithSegments("/api/api-health-runs/start-all-for-pipeline")
        || path.StartsWithSegments("/api/ehr-systems")
        || path.StartsWithSegments("/api/report-batches")
        || path.StartsWithSegments("/api/report-batch-settings");

    /// <summary>
    /// Native automation API routes are closed unless bearer auth is enabled and the route
    /// is one of the bearer routes. Anonymous access opens them only when sign-in is not
    /// required. A shell session does not open them: no Link.UI page calls these routes.
    /// </summary>
    public static bool IsClosedNativeApi(
        bool allowAnonymousAccess,
        bool requireBffSession,
        bool apiBearerEnabled,
        PathString path)
    {
        var anonymousOpensNativeApi = allowAnonymousAccess && !requireBffSession;
        if (anonymousOpensNativeApi || !IsNativeAutomationApi(path))
            return false;

        return !(apiBearerEnabled && IsBearerProtectedApi(path));
    }

    /// <summary>
    /// Paths that must render or redirect without a session: login/logout endpoints,
    /// the post-login and post-logout landings, and static files. A trailing dotted segment on an
    /// automation route is still that route. Hubs use the same sign-in rule as pages.
    /// </summary>
    public static bool IsSessionPublic(PathString path) =>
        IsAnonymousPublic(path)
        || path.StartsWithSegments("/Auth")
        || SignInRules.IsLanding(path)
        || path.StartsWithSegments("/logout")
        || path.StartsWithSegments("/swagger")
        || (Path.HasExtension(path.Value) && !AutomationSurface.IsAutomationPath(path));
}

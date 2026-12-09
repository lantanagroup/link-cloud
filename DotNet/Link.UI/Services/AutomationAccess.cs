using Link.Authorization.Permissions;
using Link.UI.Models;

namespace Link.UI.Services;

/// <summary>
/// Automation is an operator surface. The permission name is
/// <see cref="LinkSystemPermissions.IsLinkAdmin"/>.
/// </summary>
public static class AutomationAccess
{
    public static bool IsOperator(AdminBffUser? user) =>
        user?.Permissions.Contains(nameof(LinkSystemPermissions.IsLinkAdmin), StringComparer.Ordinal) == true;

    /// <summary>
    /// Anonymous dev mode (sign-in not required) keeps the automation nav.
    /// When sign-in is required, only an operator sees it.
    /// </summary>
    public static bool ShowInShell(bool automationEnabled, bool signInRequired, AdminBffUser? user)
    {
        if (!automationEnabled)
            return false;

        if (!signInRequired)
            return true;

        return IsOperator(user);
    }
}

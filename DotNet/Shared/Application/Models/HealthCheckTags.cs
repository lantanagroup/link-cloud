namespace LantanaGroup.Link.Shared.Application.Models;

/// <summary>
/// Tags that decide which health endpoint runs a check.
/// </summary>
public static class HealthCheckTags
{
    /// <summary>
    /// A check the liveness endpoint runs. Only checks that a restart can fix belong here: never a database or
    /// broker check, or an outage would restart every pod. See dev-docs/kafka-listener-loops.md.
    /// </summary>
    public const string Liveness = "live";
}

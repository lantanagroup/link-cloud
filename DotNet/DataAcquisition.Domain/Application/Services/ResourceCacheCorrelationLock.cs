namespace LantanaGroup.Link.DataAcquisition.Domain.Application.Services;

/// <summary>
/// Names the distributed lock that orders the creation of a correlation's acquisition logs against the removal of
/// that correlation's resource cache entries.
/// </summary>
/// <remarks>
/// Log creation holds it while it writes every report's logs for a correlation. The cache purge holds it while it
/// checks that no live log uses the correlation and deletes its keys. Either runs wholly before the other, so a
/// purge never deletes cache entries that a report logged a moment earlier is about to use.
/// </remarks>
public static class ResourceCacheCorrelationLock
{
    public static string Name(string correlationId) => $"da:resource-cache:{correlationId}";
}

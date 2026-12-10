using Hl7.Fhir.Model;

namespace LantanaGroup.Link.Shared.Application.Models.ResourceCache
{
    /// <summary>
    /// What one read of a cache key returned, and whether the cache served it.
    /// </summary>
    /// <remarks>
    /// When the cache served the read, its copy is exactly what was returned. When the read went to durable
    /// storage instead, the cache may hold something else, for instance after it could not be reached. See
    /// dev-docs/resource-cache.md.
    /// </remarks>
    /// <param name="Resources">The resources read, or an empty list.</param>
    /// <param name="ServedFromCache">Whether the cache's own copy was what the read returned.</param>
    public readonly record struct ResourceCacheRead(List<DomainResource> Resources, bool ServedFromCache);
}

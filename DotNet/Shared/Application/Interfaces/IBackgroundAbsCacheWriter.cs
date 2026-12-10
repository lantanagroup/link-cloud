using Hl7.Fhir.Model;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Shared.Application.Interfaces
{
    /// <summary>
    /// Persists resource cache entries to blob storage on a background queue, so that callers pay
    /// only the cost of the in-memory cache write.
    /// </summary>
    /// <remarks>
    /// One instance per process. A queue is never visible to another pod, which is why
    /// <see cref="WaitForDurableAsync"/> can only speak for writes this process enqueued. See
    /// dev-docs/resource-cache.md.
    /// </remarks>
    public interface IBackgroundAbsCacheWriter
    {
        /// <summary>
        /// Queues <paramref name="resources"/> to be persisted under <paramref name="cacheKey"/>.
        /// </summary>
        /// <remarks>
        /// Returns as soon as the write is queued. It waits only when the queue is full, which bounds
        /// memory by making callers slow down rather than letting the backlog grow.
        /// </remarks>
        /// <param name="cacheKey">The cache key to persist under.</param>
        /// <param name="resources">The resources to persist. An empty list is a no-op.</param>
        /// <param name="resourceType">The FHIR type shared by every resource.</param>
        /// <param name="cancellationToken">Cancels waiting for queue space.</param>
        Task EnqueueAsync(
            string cacheKey,
            List<DomainResource> resources,
            ResourceType resourceType,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Queues <paramref name="resources"/> to be persisted under <paramref name="cacheKey"/>, noting
        /// whether the cache entry for the key may now be missing them.
        /// </summary>
        /// <remarks>
        /// Pass true when the cache write for these resources failed and the entry could not be dropped
        /// either. The entry then holds some of the key's resources and reads as whole until a durable
        /// count is recorded against it, so this write is reported as failed unless that count is recorded
        /// once it lands. See dev-docs/resource-cache.md.
        /// </remarks>
        /// <param name="cacheKey">The cache key to persist under.</param>
        /// <param name="resources">The resources to persist. An empty list is a no-op.</param>
        /// <param name="resourceType">The FHIR type shared by every resource.</param>
        /// <param name="cacheEntryUnverified">
        /// Whether the cache entry for the key may hold only part of what durable storage will.
        /// </param>
        /// <param name="cancellationToken">Cancels waiting for queue space.</param>
        Task EnqueueAsync(
            string cacheKey,
            List<DomainResource> resources,
            ResourceType resourceType,
            bool cacheEntryUnverified,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Waits until every queued write for <paramref name="cacheKeys"/> has been persisted.
        /// </summary>
        /// <remarks>
        /// The durability barrier. Call it before marking work terminal or producing an event that
        /// names these keys, so a reader can never arrive after the cached copy is evicted but before
        /// the durable copy exists. Keys with nothing outstanding return immediately.
        /// </remarks>
        /// <param name="cacheKeys">The keys to wait on.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <exception cref="ResourceCacheDurabilityException">
        /// A write for one of these keys failed permanently. The caller must not advertise them.
        /// </exception>
        Task WaitForDurableAsync(IEnumerable<string> cacheKeys, CancellationToken cancellationToken = default);

        /// <summary>
        /// Waits until every queued write for <paramref name="cacheKeys"/> has been persisted, and fails
        /// only if one of <paramref name="references"/> was not.
        /// </summary>
        /// <remarks>
        /// Failures are recorded per resource and kept until those resources are written again, so
        /// every waiter on a key can be told. This overload tells only the waiter whose resources were
        /// in a failed write.
        /// </remarks>
        /// <param name="cacheKeys">The keys to wait on.</param>
        /// <param name="references">The caller's resources, as <c>{ResourceType}/{id}</c>.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <exception cref="ResourceCacheDurabilityException">
        /// A write holding one of <paramref name="references"/> failed permanently.
        /// </exception>
        Task WaitForDurableAsync(IEnumerable<string> cacheKeys,
                                 IReadOnlyCollection<string> references,
                                 CancellationToken cancellationToken = default);

        /// <summary>
        /// Waits until every queued write for <paramref name="correlationId"/> and its per-resource-type
        /// keys has been persisted.
        /// </summary>
        /// <remarks>
        /// The form the pipeline actually uses, because a caller knows its correlation but not which
        /// cache keys its own work happened to touch. Waiting on the whole correlation is a superset of
        /// that, which is what makes it a safe barrier.
        /// </remarks>
        /// <param name="correlationId">The correlation to wait on.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        /// <exception cref="ResourceCacheDurabilityException">
        /// A write for one of the correlation's keys failed permanently.
        /// </exception>
        Task WaitForCorrelationAsync(string correlationId, CancellationToken cancellationToken = default);

        /// <summary>
        /// Discards queued writes for <paramref name="cacheKeys"/> and clears any recorded failure.
        /// </summary>
        /// <remarks>
        /// Called when the keys are being deleted, so that a write still sitting in the queue cannot
        /// recreate what was just removed. Writes already in progress are allowed to finish; the
        /// delete that follows removes whatever they wrote.
        /// </remarks>
        /// <param name="cacheKeys">The keys whose queued writes should be discarded.</param>
        void Cancel(IEnumerable<string> cacheKeys);

        /// <summary>
        /// Discards queued writes for <paramref name="cacheKeys"/> and waits until nothing is still
        /// writing them.
        /// </summary>
        /// <remarks>
        /// <para>
        /// What a caller that is about to <i>write</i> these keys needs, rather than
        /// <see cref="Cancel"/>, which only suits a caller about to delete them. A write already
        /// executing has passed every generation check; when it finishes it sees the key was
        /// cancelled and removes it from durable storage, which would discard whatever the caller
        /// wrote in the meantime. Waiting for that to happen first makes the caller's write the last
        /// one.
        /// </para>
        /// <para>
        /// Does not report a failed write. The caller is replacing the key's contents outright, so a
        /// failure describing the contents being replaced is no longer owed to anyone, and it is
        /// cleared along with the queued writes.
        /// </para>
        /// <para>
        /// Only covers writes this process enqueued, and only those enqueued before the call. The
        /// caller is responsible for there being no concurrent producer for these keys.
        /// </para>
        /// </remarks>
        /// <param name="cacheKeys">The keys whose queued and in-progress writes should be settled.</param>
        /// <param name="cancellationToken">Cancels the wait.</param>
        Task CancelAndDrainAsync(IEnumerable<string> cacheKeys, CancellationToken cancellationToken = default);
    }
}

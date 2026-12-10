using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.ResourceCache;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using StackExchange.Redis.Extensions.Core.Abstractions;
using System.Text.Json;
using Task = System.Threading.Tasks.Task;

namespace LantanaGroup.Link.Shared.Application.Services.ResourceCache
{
    public class RedisResourceCache : IResourceCache
    {
        private readonly IRedisDatabase _redisDatabase;
        private readonly ILogger<RedisResourceCache> _logger;
        private readonly TimeSpan _cacheEntryTtl;

        public RedisResourceCache(
            IRedisDatabase redisDatabase,
            IOptions<ResourceCacheSettings> settings,
            ILogger<RedisResourceCache> logger)
        {
            _redisDatabase = redisDatabase;
            _logger = logger;

            var cacheEntryTtlDays = settings.Value.Redis.CacheEntryTtlDays;
            if (cacheEntryTtlDays <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(settings),
                    "ResourceCache:Redis:CacheEntryTtlDays must be greater than zero.");
            }

            _cacheEntryTtl = TimeSpan.FromDays(cacheEntryTtlDays);
        }

        public async Task DeleteAsync(List<string> cacheKeys, CancellationToken cancellationToken = default)
        {
            var database = _redisDatabase.Database;
            await Task.WhenAll(cacheKeys.Select(cacheKey => database.KeyDeleteAsync(cacheKey))).WaitAsync(cancellationToken);
        }

        /// <inheritdoc/>
        public async Task<ResourceCacheRead> GetWithSourceAsync(string cacheKey,
                                                                CancellationToken cancellationToken = default)
        {
            return new ResourceCacheRead(await GetAsync(cacheKey, cancellationToken), ServedFromCache: true);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Used on its own, Redis is the only store, so its copy is the record and nothing is removed.
        /// <see cref="HybridResourceCache"/> removes its Redis copy with <see cref="DeleteAsync"/>.
        /// </remarks>
        public Task DropCachedCopyAsync(string cacheKey, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public async Task<List<DomainResource>> GetAsync(string cacheKey, CancellationToken cancellationToken = default)
        {
            var hashEntries = await _redisDatabase.Database.HashGetAllAsync(cacheKey).WaitAsync(cancellationToken);

            if (hashEntries == null || hashEntries.Length == 0) {
                return new List<DomainResource>();
            }

            List<DomainResource> resources = new List<DomainResource>();

            foreach (var entry in hashEntries) {
                // Metadata about the entry, not a resource in it. Without this the deserialize below
                // throws and logs an error for it on every read -- and the count that describes the
                // entry is present on every entry that has had a durable write.
                if (entry.Name.ToString().StartsWith(MetadataFieldPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                try
                {
                    DomainResource resource = JsonSerializer.Deserialize<DomainResource>((string?)entry.Value, LinkFhirSerializerOptions.ForFhirLenientSerialization);
                    resources.Add(resource);
                }
                catch (Exception ex) 
                {
                    //We aren't going to dead letter the event if we have issues deserializing the resource, but will log it.
                    _logger.LogError("Failed to deserialize FHIR Domain resource for Redis entry: {entryName}", entry.Name.ToString());
                }
            }

            return resources;
        }

        public ResourceType GetResourceTypeByCacheKey(string cacheKey)
        {
            string[] splitKey = cacheKey.Split(":");
            
            if (splitKey.Length != 2) 
            {
                throw new Exception($"Cache key '{cacheKey}' does not contain required ':' divider. Expected format is <correlation id>:<resource type>");
            }

            if (Enum.TryParse<ResourceType>(splitKey[1], out var resourceType))
            {
                return resourceType;
            }
            else
            {
                throw new Exception($"Could not parse the Redis cache key '{cacheKey}' into a valid FHIR Resource Type");
            }
        }

        /// <summary>
        /// Field-name prefix reserved for metadata describing the entry rather than a resource in it.
        /// </summary>
        /// <remarks>
        /// Shared with MeasureEval, which skips these fields when it reads an entry
        /// (<c>RedisResourceService.METADATA_FIELD_PREFIX</c>). Resource fields are always
        /// <c>resourceType/resourceId</c>, so the two cannot collide. Metadata lives in the entry's own
        /// hash so that one lifetime covers both and deleting the entry clears its metadata with it.
        /// See dev-docs/resource-cache.md.
        /// </remarks>
        private const string MetadataFieldPrefix = "__";

        /// <summary>
        /// Hash field holding the count durable storage is known to hold for the entry.
        /// </summary>
        private const string DurableResourceCountField = MetadataFieldPrefix + "durableResourceCount";

        public async Task AppendResourcesAsync(string cacheKey, List<DomainResource> resources, ResourceType resourceType, CancellationToken cancellationToken = default)
        {
            List<HashEntry> correlationHash = new List<HashEntry>();

            foreach (var resource in resources)
            {
                correlationHash.Add(new HashEntry(resource.TypeName + "/" + resource.Id, resource.ToJson()));
            }

            await _redisDatabase.Database.HashSetAsync(cacheKey, correlationHash.ToArray()).WaitAsync(cancellationToken);
            await _redisDatabase.Database.KeyExpireAsync(cacheKey, _cacheEntryTtl).WaitAsync(cancellationToken);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Clear and repopulate in one transaction. Done as two commands the key is observably empty in
        /// between, and a reader landing there would fall through to durable storage for a key that is
        /// about to be perfectly good.
        /// </remarks>
        public async Task ReplaceResourcesAsync(
            string cacheKey,
            List<DomainResource> resources,
            ResourceType resourceType,
            CancellationToken cancellationToken = default)
        {
            var database = _redisDatabase.Database;

            if (resources == null || resources.Count == 0)
            {
                await database.KeyDeleteAsync(cacheKey).WaitAsync(cancellationToken);
                return;
            }

            var correlationHash = resources
                .Select(resource => new HashEntry(resource.TypeName + "/" + resource.Id, resource.ToJson()))
                .ToArray();

            // One transaction, from the one database instance: a transaction cannot be created on one
            // connection and executed on another.
            var transaction = database.CreateTransaction();

            // Held, not awaited here: these only complete once Execute runs, so awaiting one before
            // that would deadlock. They are observed afterwards instead -- dropping them means a
            // transaction that is abandoned or declined leaves faulted tasks nobody read, which
            // resurface later as unobserved task exceptions far from the cause.
            var queued = new[]
            {
                transaction.KeyDeleteAsync(cacheKey),
                transaction.HashSetAsync(cacheKey, correlationHash),
                transaction.KeyExpireAsync(cacheKey, _cacheEntryTtl)
            };

            try
            {
                if (!await transaction.ExecuteAsync().WaitAsync(cancellationToken))
                {
                    throw new InvalidOperationException(
                        $"Redis declined the transaction replacing resource cache key '{cacheKey}'.");
                }

                // Completed by the Execute above, so this does not wait on the network again.
                await Task.WhenAll(queued);
            }
            catch
            {
                // Read the outcomes so none of them is left unobserved, then let the original failure
                // stand -- it describes the replace, which is what the caller has to act on.
                ObserveQueued(queued);
                throw;
            }
        }

        /// <summary>
        /// Marks the transaction's queued results as observed without letting their faults escape.
        /// </summary>
        private static void ObserveQueued(IEnumerable<Task> queued)
        {
            foreach (var task in queued)
            {
                _ = task.ContinueWith(
                    completed => _ = completed.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        /// <summary>
        /// Completes immediately: this cache has no separate durable tier to wait for.
        /// </summary>
        public Task WaitForDurableAsync(string correlationId, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Completes immediately: this cache has no separate durable tier to wait for.
        /// </summary>
        public Task WaitForDurableAsync(IEnumerable<string> cacheKeys, CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        /// <summary>
        /// Completes immediately: this cache has no separate durable tier to wait for.
        /// </summary>
        public Task WaitForDurableAsync(IEnumerable<string> cacheKeys,
                                        IReadOnlyCollection<string> references,
                                        CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public async Task<bool> HasResourcesAsync(string cacheKey, CancellationToken cancellationToken = default)
        {
            // Asks the same question GetResourceCountAsync answers, so it has to discount the same
            // field. A durable count published after the entry was evicted recreates the key holding
            // nothing but that field, and a bare hash length then reports resources that are not
            // there -- which is how an empty key survives the tail's prune.
            return await GetResourceCountAsync(cacheKey, cancellationToken) > 0;
        }

        /// <inheritdoc/>
        public async Task<int> GetResourceCountAsync(string cacheKey, CancellationToken cancellationToken = default)
        {
            var length = await _redisDatabase.Database.HashLengthAsync(cacheKey).WaitAsync(cancellationToken);

            if (length == 0)
            {
                return 0;
            }

            // The durable-count field shares the hash with the resources, so it must not be counted as
            // one. It cannot collide with a resource field, which is always "<type>/<id>".
            var hasCount = await _redisDatabase.Database
                .HashExistsAsync(cacheKey, DurableResourceCountField)
                .WaitAsync(cancellationToken);

            return (int)(hasCount ? length - 1 : length);
        }

        /// <inheritdoc/>
        public async Task<DurableResourceCount> GetDurableResourceCountAsync(string cacheKey, CancellationToken cancellationToken = default)
        {
            var value = await _redisDatabase.Database
                .HashGetAsync(cacheKey, DurableResourceCountField)
                .WaitAsync(cancellationToken);

            if (!value.HasValue)
            {
                return DurableResourceCount.NotRecorded;
            }

            if (!int.TryParse(value.ToString(), out var count))
            {
                // Only this writer records the field, so a value that will not parse means something
                // overwrote it. Said out loud rather than silently treated as absent: the entry is
                // still served, but nothing checked whether it was whole.
                _logger.LogWarning(
                    "The recorded durable resource count for {CacheKey} could not be read as a number, "
                    + "so the entry was served without the partial-entry check.",
                    cacheKey.SanitizeForLog());

                return DurableResourceCount.Unusable;
            }

            return DurableResourceCount.Of(count);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Always true: this store is the record, so there is nothing it could be missing.
        /// </remarks>
        public Task<bool> IsEntryCompleteAsync(string cacheKey, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        /// <inheritdoc/>
        public async Task SetDurableResourceCountAsync(string cacheKey, int count, CancellationToken cancellationToken = default)
        {
            await _redisDatabase.Database
                .HashSetAsync(cacheKey, DurableResourceCountField, count)
                .WaitAsync(cancellationToken);

            // The field is written after the entry, so refresh the lifetime with it rather than leaving
            // the entry expiring on the clock of its last resource write.
            await _redisDatabase.Database.KeyExpireAsync(cacheKey, _cacheEntryTtl).WaitAsync(cancellationToken);
        }
    }
}

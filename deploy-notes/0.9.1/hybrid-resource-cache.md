# Hybrid resource cache: blob storage is the durable copy, Redis is a read cache

Required: Measure Evaluation will not start without the blob storage settings below, and deploying the
services in the wrong order sends patients to an error topic.

DataAcquisition, Normalization and Measure Evaluation now write every cached resource to both Redis and
blob storage, and read from Redis first, falling back to blob storage. A Redis eviction costs a slower read
instead of losing the patient's data. The `CacheType` field is gone from the `ResourcesAcquired` and
`ResourcesNormalized` messages.

## Before deploying

1. Give Measure Evaluation the resource cache's blob storage settings in App Configuration. They must point at
   the same place the .NET services write to, under `ResourceCache:BlobStorage`:

   - `/resource-cache/blob-storage/connection-string`: the same storage account as `ConnectionString`, stored as a
     Key Vault reference with content type `application/vnd.microsoft.appconfig.keyvaultref+json`.
   - `/resource-cache/blob-storage/blob-container-name`: the same value as `BlobContainerName`.
   - `/resource-cache/blob-storage/blob-root`: the same value as `BlobRoot`, only if the .NET services set one.

   Skip this step if these are already set.

2. Set the Redis instance's `maxmemory-policy` to an evicting policy such as `allkeys-lru`, not `noeviction`.
   The services no longer check Redis memory themselves; when Redis is full it must evict, not reject writes.
   The same Redis also holds the services' locks, so watch `evicted_keys` after the release.

## Deployment order

Deploy Measure Evaluation **before, or together with,** DataAcquisition and Normalization.

The new Measure Evaluation accepts messages with or without `CacheType`. The 0.9.0 Measure Evaluation rejects
a message without it, and sends it straight to `ResourcesNormalized-Error` without retrying. So if the new
Normalization runs against the old Measure Evaluation, every patient it finishes lands on that topic instead of
being evaluated.

## Configuration no longer read

`ResourceCache:Redis:MemoryThresholdPercent` and `ResourceCache:Redis:MaxMemoryBytes` are no longer read and can
be removed.

## Optional

- New settings for the background blob writer, all with working defaults: `ResourceCache:AbsWriter:QueueCapacity`,
  `MaxConcurrency`, `MaxCoalescedResources`, `MaxRetryAttempts`, `RetryBaseDelayMilliseconds` and
  `DrainTimeoutSeconds`.
- `Telemetry:DeploymentEnvironment` (.NET) and `/telemetry/deploymentEnvironment` (Measure Evaluation) name the
  environment on the services' metrics, for when several environments share one Prometheus.
- `dashboards/resource-cache.json` is a Grafana dashboard for the cache's hits and fallbacks.

See `dev-docs/resource-cache.md` for the design.

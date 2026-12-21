using MongoDB.Driver;

namespace Link.UI.Services.ReportBatches;

public sealed class ReportBatchWriteConflictException(Guid batchId)
    : InvalidOperationException($"Report batch {batchId} was saved by someone else. Reload it and try again.")
{
    public Guid BatchId { get; } = batchId;
}

public sealed class MongoReportBatchStore(IMongoDatabase database, ILogger<MongoReportBatchStore> logger) : IReportBatchStore
{
    public const string CollectionName = "automation_report_batches";

    private readonly IMongoCollection<ReportBatchDocument> _collection =
        database.GetCollection<ReportBatchDocument>(CollectionName);

    public async Task EnsureIndexesAsync(CancellationToken cancellationToken = default)
    {
        var status = new CreateIndexModel<ReportBatchDocument>(
            Builders<ReportBatchDocument>.IndexKeys.Ascending(batch => batch.Status),
            new CreateIndexOptions { Name = "status" });
        // Cosmos rejects a sort on a field that has no index. History lists the newest batches.
        var created = new CreateIndexModel<ReportBatchDocument>(
            Builders<ReportBatchDocument>.IndexKeys.Descending(batch => batch.CreatedAt),
            new CreateIndexOptions { Name = "createdAt" });
        // Equality only. A launch is a handful of batches, sorted in memory.
        var launch = new CreateIndexModel<ReportBatchDocument>(
            Builders<ReportBatchDocument>.IndexKeys.Ascending(batch => batch.LaunchId),
            new CreateIndexOptions { Name = "launchId" });
        await CreateIndexAsync(status, cancellationToken);
        await CreateIndexAsync(created, cancellationToken);
        await CreateIndexAsync(launch, cancellationToken);
    }

    private async Task CreateIndexAsync(
        CreateIndexModel<ReportBatchDocument> model,
        CancellationToken cancellationToken)
    {
        try
        {
            await _collection.Indexes.CreateOneAsync(model, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Report batch index {IndexName} could not be created. The other indexes are still attempted.",
                model.Options.Name);
        }
    }

    public Task InsertAsync(ReportBatchDocument batch, CancellationToken cancellationToken = default)
        => _collection.InsertOneAsync(batch, cancellationToken: cancellationToken);

    public async Task<ReportBatchDocument?> GetAsync(Guid batchId, CancellationToken cancellationToken = default)
        => await _collection.Find(batch => batch.BatchId == batchId).FirstOrDefaultAsync(cancellationToken);

    public async Task ReplaceAsync(ReportBatchDocument batch, CancellationToken cancellationToken = default)
    {
        var expected = batch.Version;
        batch.Version = expected + 1;
        try
        {
            var result = await _collection.ReplaceOneAsync(
                existing => existing.BatchId == batch.BatchId && existing.Version == expected,
                batch,
                new ReplaceOptions { IsUpsert = false },
                cancellationToken);
            if (result.MatchedCount == 0)
                throw new ReportBatchWriteConflictException(batch.BatchId);
        }
        catch
        {
            batch.Version = expected;
            throw;
        }
    }

    public async Task<IReadOnlyList<ReportBatchDocument>> ListActiveAsync(CancellationToken cancellationToken = default)
    {
        var filter = Builders<ReportBatchDocument>.Filter.In(
            batch => batch.Status,
            [ReportBatchStatus.Queued, ReportBatchStatus.Running]);
        return await _collection.Find(filter).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReportBatchDocument>> ListRecentAsync(int limit, CancellationToken cancellationToken = default)
    {
        if (limit < 1)
            return [];

        return await _collection
            .Find(FilterDefinition<ReportBatchDocument>.Empty)
            .SortByDescending(batch => batch.CreatedAt)
            .Limit(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReportBatchDocument>> ListByLaunchAsync(
        Guid launchId,
        CancellationToken cancellationToken = default)
        => await _collection.Find(batch => batch.LaunchId == launchId).ToListAsync(cancellationToken);
}

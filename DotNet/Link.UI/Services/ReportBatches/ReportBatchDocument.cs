using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Link.UI.Services.ReportBatches;

public static class ReportBatchStatus
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";

    public static bool IsOpen(string? status)
        => status is Queued or Running;
}

public static class ReportBatchItemStatus
{
    public const string Queued = "Queued";
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
    public const string Cancelled = "Cancelled";

    public static bool IsTerminal(string? status)
        => status is Succeeded or Failed or Cancelled;
}

/// <summary>One batch of report runs for a single named EHR system.</summary>
[BsonIgnoreExtraElements]
public sealed class ReportBatchDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid BatchId { get; set; }

    public string EhrSystem { get; set; } = string.Empty;

    /// <summary>
    /// Set when this batch was started with other EHR batches from one launch.
    /// Absent on a batch started on its own.
    /// </summary>
    [BsonIgnoreIfNull]
    [BsonRepresentation(BsonType.String)]
    public Guid? LaunchId { get; set; }

    /// <summary>
    /// How many EHR batches the launch saves. Until that many are stored, or
    /// after the launch is marked failed, the saved batches are not dispatched.
    /// Absent on a batch started on its own.
    /// </summary>
    [BsonIgnoreIfNull]
    public int? LaunchSliceCount { get; set; }

    /// <summary>
    /// Set on every saved batch of a launch when a later slice fails, before the
    /// launch releases the dispatcher, so no pass starts work from that launch.
    /// </summary>
    [BsonIgnoreIfDefault]
    public bool LaunchFailed { get; set; }

    /// <summary>
    /// The user who launched the batch. Queued starts, including ones after a
    /// restart, use this. Absent when the launch had no signed-in user to record.
    /// </summary>
    [BsonIgnoreIfNull]
    public string? InitiatorId { get; set; }

    [BsonIgnoreIfNull]
    public string? InitiatorName { get; set; }

    /// <summary>
    /// Cap copied when the batch was dispatched. A later settings change does not resize it.
    /// Open batches share one ceiling: the highest cap among them. They do not each get that many runs.
    /// </summary>
    public int MaxConcurrency { get; set; }

    /// <summary>
    /// Incremented on every successful replace. A writer must send the version it read.
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// Process that last saved this open batch. Empty once the batch is closed.
    /// </summary>
    [BsonIgnoreIfNull]
    public string? OwnerId { get; set; }

    /// <summary>
    /// While this is in the future, another process leaves the batch alone.
    /// A dead owner stops refreshing it, and the lease then expires.
    /// </summary>
    [BsonIgnoreIfNull]
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset? OwnerLeaseUntil { get; set; }

    public string Status { get; set; } = ReportBatchStatus.Queued;

    public bool CancelRequested { get; set; }

    public List<ReportBatchItemDocument> Items { get; set; } = [];

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset CreatedAt { get; set; }

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset? StartedAt { get; set; }

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>
    /// One copy of each scenario as it was at launch. Queued items start from
    /// this, not from a later read of the scenario store.
    /// </summary>
    [BsonIgnoreIfNull]
    public List<ReportBatchScenarioSnapshot>? ScenarioSnapshots { get; set; }
}

[BsonIgnoreExtraElements]
public sealed class ReportBatchScenarioSnapshot
{
    [BsonRepresentation(BsonType.String)]
    public Guid ScenarioId { get; set; }

    public string DefinitionJson { get; set; } = string.Empty;
}

[BsonIgnoreExtraElements]
public sealed class ReportBatchItemDocument
{
    public int Ordinal { get; set; }

    [BsonRepresentation(BsonType.String)]
    public Guid ScenarioId { get; set; }

    public string ScenarioName { get; set; } = string.Empty;

    public bool IsMetricsRun { get; set; }

    [BsonIgnoreIfNull]
    [BsonRepresentation(BsonType.String)]
    public Guid? RunId { get; set; }

    /// <summary>
    /// Set before the run is started and cleared once the run id is saved.
    /// A queued item that still has one was interrupted and must not be started again.
    /// </summary>
    [BsonIgnoreIfNull]
    [BsonRepresentation(BsonType.String)]
    public Guid? StartAttemptId { get; set; }

    public string Status { get; set; } = ReportBatchItemStatus.Queued;

    [BsonIgnoreIfNull]
    public string? Error { get; set; }
}

/// <summary>One EHR's scenarios and cap inside a multi-EHR launch.</summary>
public sealed record ReportBatchLaunchSlice(
    string? EhrSystem,
    IReadOnlyList<Guid>? ScenarioIds,
    int? MaxConcurrency);

/// <summary>The batches created for one launch. Each batch keeps its own EHR.</summary>
public sealed record ReportBatchLaunchStarted(
    Guid LaunchId,
    IReadOnlyList<ReportBatchDocument> Batches);

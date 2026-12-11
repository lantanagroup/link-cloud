using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Automation.UI.Services.Persistence;

public sealed class ApiHealthExecutionRunDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    [BsonRepresentation(BsonType.String)]
    public Guid? SeedRunId { get; set; }
    public string? SeedRunName { get; set; }

    public string Scope { get; set; } = string.Empty;
    public string? ServiceName { get; set; }

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset StartedAt { get; set; }

    public string? Phase { get; set; }
    public string? Message { get; set; }
    public bool IsError { get; set; }
    public bool IsCompleted { get; set; }
    public bool Failed { get; set; }
    public string? Error { get; set; }

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>TestRail runs that accepted this execution's results. Empty when nothing was published.</summary>
    public List<TestRailRunReference> TestRailRuns { get; set; } = [];
    /// <summary>
    /// False when this run must not publish to TestRail.
    /// Older rows omit the field and still publish when TestRail is configured.
    /// </summary>
    [BsonDefaultValue(true)]
    public bool PublishToTestRail { get; set; } = true;

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset UpdatedAt { get; set; }
}

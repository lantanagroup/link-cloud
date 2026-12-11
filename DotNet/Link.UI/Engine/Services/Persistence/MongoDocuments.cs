using LantanaGroup.Link.Automation.Link.Models;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Automation.UI.Services.Persistence;

/// <summary>MongoDB document for automation_runs collection.</summary>
[BsonIgnoreExtraElements]
public sealed class AutomationRunDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    public string FacilityId { get; set; } = string.Empty;
    /// <summary>True when this run created <see cref="FacilityId"/> rather than reusing a tenant.</summary>
    public bool AutomationCreatedFacility { get; set; }
    public string ReportId { get; set; } = string.Empty;

    /// <summary>
    /// Older rows stored a report-generation counter here. This build does not
    /// increment it. The property stays so those rows still deserialize.
    /// </summary>
    public long SnapshotEpoch { get; set; }

    public string RunName { get; set; } = string.Empty;
    public string Scenario { get; set; } = string.Empty;
    public string SelectedMeasure { get; set; } = string.Empty;
    public int PatientCount { get; set; }
    public int ResourcesPerPatient { get; set; }
    public int Seed { get; set; }
    public bool IsMetricsRun { get; set; }
    public string? RunConfigurationJson { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Error { get; set; }
    /// <summary>Short note of what this run kept or removed.</summary>
    public string? RetentionNotice { get; set; }
    public string? InitiatedById { get; set; }
    public string? InitiatedByName { get; set; }
    /// <summary>Formatted operation-failure blocks. Capped at record time. Older rows omit the field.</summary>
    public List<string> FailureDetails { get; set; } = [];

    // Store DateTimeOffset values as native BSON ISODate (UTC) so server-side range
    // queries and indexes work. The driver's default representation is a two-element
    // array [ticks, offsetMinutes], which is not indexable and makes $gte/$lte fall
    // into Mongo's per-element array match semantics (silently dropping docs).
    //
    // Reads remain compatible with legacy array-form documents because the driver's
    // DateTimeOffsetSerializer is polymorphic on the read path (Array, DateTime,
    // Document, and String representations all deserialize correctly). New writes
    // use ISODate because of the attribute below.
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsActive { get; set; } = true;
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset StartedAt { get; set; }
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Human-readable pipeline duration (report created ? submitted). Populated at run completion.</summary>
    public string? Duration { get; set; }
    [BsonRepresentation(BsonType.String)]
    public Guid? GeneratedTemplateCacheVersionId { get; set; }
    public int? GeneratedTemplateCacheVersionNumber { get; set; }
    public string? GeneratedTemplateCacheScenarioKey { get; set; }
    public string? GeneratedTemplateSetHash { get; set; }
    public List<TestRailRunReference> TestRailRuns { get; set; } = [];
    /// <summary>
    /// False when this run must not publish to TestRail.
    /// Older rows omit the field and still publish when TestRail is configured.
    /// </summary>
    [BsonDefaultValue(true)]
    public bool PublishToTestRail { get; set; } = true;
}

/// <summary>Facility Automation created whose run summary was deleted before teardown.</summary>
public sealed class OwnedFacilityTombstoneDocument
{
    [BsonId]
    public string FacilityId { get; set; } = string.Empty;

    public string RunId { get; set; } = string.Empty;

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The deleted run's cleanup timestamp. Teardown waits until this is older than retention.</summary>
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset EligibleAt { get; set; }
}

/// <summary>Facility id already torn down for a run whose snapshot is still waiting to be purged.</summary>
public sealed class FacilityTeardownProgressDocument
{
    [BsonId]
    public ObjectId Id { get; set; }

    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    public string FacilityId { get; set; } = string.Empty;
}

/// <summary>MongoDB document for automation_run_inputs collection.</summary>
public sealed class AutomationRunInputDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    [BsonRepresentation(BsonType.String)]
    public Guid? ScenarioId { get; set; }

    public string? ScenarioName { get; set; }
    public string? RunConfigurationJson { get; set; }

    [BsonRepresentation(BsonType.String)]
    public List<Guid> ImportedBundleIds { get; set; } = [];

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset CreatedAt { get; set; }

    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One row in automation_snapshots. A normal snapshot is a single document.
/// A payload over the chunk size is a header (ChunkIndex -1) plus ordered
/// chunk documents that share Revision.
/// </summary>
public sealed class DomainSnapshotDocument
{
    [BsonId]
    public ObjectId Id { get; set; }

    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    public string Domain { get; set; } = string.Empty;

    /// <summary>
    /// Serialized domain payload as plain JSON text, or one slice of it.
    /// Using plain JSON avoids Mongo extended-JSON date serialization
    /// surprises during round-trips through System.Text.Json.
    /// </summary>
    public string Data { get; set; } = string.Empty;

    /// <summary>Null for a single document. -1 for a chunk header. 0+ for a slice.</summary>
    [BsonIgnoreIfNull]
    public int? ChunkIndex { get; set; }

    [BsonIgnoreIfNull]
    public int? ChunkCount { get; set; }

    /// <summary>Shared by a header and its slices. Null on a single document.</summary>
    [BsonIgnoreIfNull]
    public string? Revision { get; set; }

    /// <summary>
    /// New writes use BSON ISODate. Older rows may still be the driver array
    /// form [ticks, offsetMinutes]. The DateTimeOffset serializer reads both.
    /// BSON dates are millisecond precision.
    /// </summary>
    [BsonRepresentation(BsonType.DateTime)]
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>MongoDB document for an ordered chunk in automation_run_logs.</summary>
public sealed class RunLogDocument
{
    [BsonId]
    public string Id { get; set; } = string.Empty;

    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    public int ChunkNumber { get; set; }
    public int LineCount { get; set; }
    public int BsonByteCount { get; set; }
    public List<string> Lines { get; set; } = [];
    public List<long> LineSequences { get; set; } = [];
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class RunLogSequenceDocument
{
    [BsonId]
    [BsonRepresentation(BsonType.String)]
    public Guid RunId { get; set; }

    public long NextSequence { get; set; }
}

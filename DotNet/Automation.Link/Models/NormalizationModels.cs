using System.Runtime.Serialization;
namespace Automation.UI.Models;

/// <summary>
/// A reusable normalization operation definition stored locally in MongoDB.
/// This captures the operation type and its configuration parameters so they can
/// be composed into sequences and suites without hitting the remote Normalization API.
/// </summary>
[DataContract]
public class NormalizationOperationDefinition
{
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();
    [DataMember]
    public string Name { get; set; } = string.Empty;
    [DataMember]
    public string? Description { get; set; }
    [DataMember]
    public string OperationType { get; set; } = string.Empty;

    /// <summary>FHIR resource types this operation applies to (e.g. "Location", "Encounter").</summary>
    [DataMember]
    public List<string> ResourceTypes { get; set; } = [];

    // --- CopyProperty fields ---
    [DataMember]
    public string? SourceFhirPath { get; set; }
    [DataMember]
    public string? TargetFhirPath { get; set; }

    // --- ConditionalTransform fields ---
    [DataMember]
    public string? ConditionTargetFhirPath { get; set; }
    [DataMember]
    public object? ConditionTargetValue { get; set; }
    [DataMember]
    public List<NormalizationCondition> Conditions { get; set; } = [];

    // --- CodeMap fields ---
    [DataMember]
    public string? CodeMapFhirPath { get; set; }
    [DataMember]
    public List<NormalizationCodeSystemMap> CodeSystemMaps { get; set; } = [];

    // --- RemoveExtensions fields ---
    [DataMember]
    public List<string> ExtensionUrls { get; set; } = [];

    // --- CopyLocationAliasToTypeIteratively fields ---
    [DataMember]
    public int MaxIterations { get; set; } = 15;
    [DataMember]
    public bool SplitOnComma { get; set; }

    // --- CopyLocation has no extra fields ---

    [DataMember]
    public bool IsSystem { get; set; }
    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[DataContract]
public class NormalizationCondition
{
    [DataMember]
    public string FhirPathSource { get; set; } = string.Empty;
    [DataMember]
    public string Operator { get; set; } = "Equal";
    [DataMember]
    public object? Value { get; set; }
}

[DataContract]
public class NormalizationCodeSystemMap
{
    [DataMember]
    public string SourceSystem { get; set; } = string.Empty;
    [DataMember]
    public string TargetSystem { get; set; } = string.Empty;
    [DataMember]
    public Dictionary<string, NormalizationCodeMapEntry> CodeMaps { get; set; } = new();
}

[DataContract]
public class NormalizationCodeMapEntry
{
    [DataMember]
    public string Code { get; set; } = string.Empty;
    [DataMember]
    public string Display { get; set; } = string.Empty;
}

/// <summary>
/// An ordered series of normalization operations grouped by resource type.
/// </summary>
[DataContract]
public class NormalizationSequenceDefinition
{
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();
    [DataMember]
    public string Name { get; set; } = string.Empty;
    [DataMember]
    public string? Description { get; set; }

    /// <summary>Ordered list of operation IDs in this sequence.</summary>
    [DataMember]
    public List<NormalizationSequenceEntry> Entries { get; set; } = [];

    [DataMember]
    public bool IsSystem { get; set; }
    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

[DataContract]
public class NormalizationSequenceEntry
{
    /// <summary>Reference to a <see cref="NormalizationOperationDefinition.Id"/>.</summary>
    [DataMember]
    public Guid OperationId { get; set; }

    /// <summary>Order in the sequence (1-based).</summary>
    [DataMember]
    public int Sequence { get; set; }
}

/// <summary>
/// A bundle of operations and sequences that together represent a complete normalization
/// configuration selectable on a scenario.
/// </summary>
[DataContract]
public class NormalizationSuiteDefinition
{
    [DataMember]
    public Guid Id { get; set; } = Guid.NewGuid();
    [DataMember]
    public string Name { get; set; } = string.Empty;
    [DataMember]
    public string? Description { get; set; }

    /// <summary>Operation IDs included directly (not part of a sequence).</summary>
    [DataMember]
    public List<Guid> OperationIds { get; set; } = [];

    /// <summary>Sequence IDs included in this suite.</summary>
    [DataMember]
    public List<Guid> SequenceIds { get; set; } = [];

    [DataMember]
    public bool IsSystem { get; set; }
    [DataMember]
    public bool IsDefault { get; set; }
    [DataMember]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

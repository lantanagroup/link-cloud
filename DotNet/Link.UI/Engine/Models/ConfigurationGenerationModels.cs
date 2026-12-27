using System.Runtime.Serialization;
namespace Automation.UI.Models;

[DataContract]
public sealed class BundleConfigFingerprint
{
    [DataMember]
    public Dictionary<string, int> ResourceCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    [DataMember]
    public List<LocationIdentifierHint> LocationIdentifiers { get; set; } = [];
    [DataMember]
    public List<LocationTypeHint> LocationTypes { get; set; } = [];
    [DataMember]
    public List<string> LocationAliases { get; set; } = [];
    [DataMember]
    public List<RawLocationHint> RawLocations { get; set; } = [];
    [DataMember]
    public List<ExtensionHint> Extensions { get; set; } = [];
    [DataMember]
    public List<CodingHint> Codings { get; set; } = [];
    [DataMember]
    public int LocationCount { get; set; }
    [DataMember]
    public int PatientCount { get; set; }
    [DataMember]
    public int LocationsWithoutIdentifier { get; set; }
}

[DataContract]
public sealed class LocationIdentifierHint
{
    [DataMember]
    public string System { get; set; } = "";
    [DataMember]
    public string Value { get; set; } = "";
}

[DataContract]
public sealed class LocationTypeHint
{
    [DataMember]
    public string System { get; set; } = "";
    [DataMember]
    public string Code { get; set; } = "";
}

[DataContract]
public sealed class RawLocationHint
{
    [DataMember]
    public List<LocationTypeHint> Types { get; set; } = [];
    [DataMember]
    public List<string> Aliases { get; set; } = [];
}

[DataContract]
public sealed class ExtensionHint
{
    [DataMember]
    public string Url { get; set; } = "";
    [DataMember]
    public string ResourceType { get; set; } = "";
}

[DataContract]
public sealed class CodingHint
{
    [DataMember]
    public string ResourceType { get; set; } = "";
    [DataMember]
    public string Path { get; set; } = "";
    [DataMember]
    public string System { get; set; } = "";
    [DataMember]
    public string Code { get; set; } = "";
    [DataMember]
    public string? Display { get; set; }
}

[DataContract]
public sealed class ReuseCandidate
{
    [DataMember]
    public Guid Id { get; set; }
    [DataMember]
    public string Name { get; set; } = "";
    [DataMember]
    public string Kind { get; set; } = "";
    [DataMember]
    public double Score { get; set; }
    [DataMember]
    public string Recommendation { get; set; } = "";
    [DataMember]
    public string Reason { get; set; } = "";
}

[DataContract]
public sealed class GeneratedOrmProposal
{
    [DataMember]
    public string SuggestedName { get; set; } = "";
    [DataMember]
    public string SuggestedDescription { get; set; } = "";
    [DataMember]
    public List<OrganizationResourceMapCondition> Conditions { get; set; } = [];
    [DataMember]
    public List<ReuseCandidate> Reuse { get; set; } = [];
    [DataMember]
    public List<string> Notes { get; set; } = [];
}

[DataContract]
public sealed class GeneratedNormalizationOperationProposal
{
    [DataMember]
    public string OperationType { get; set; } = "";
    [DataMember]
    public string SuggestedName { get; set; } = "";
    [DataMember]
    public string SuggestedDescription { get; set; } = "";
    [DataMember]
    public List<string> ResourceTypes { get; set; } = [];
    [DataMember]
    public string? SourceFhirPath { get; set; }
    [DataMember]
    public string? TargetFhirPath { get; set; }
    [DataMember]
    public string? ConditionTargetFhirPath { get; set; }
    [DataMember]
    public object? ConditionTargetValue { get; set; }
    [DataMember]
    public List<NormalizationCondition> Conditions { get; set; } = [];
    [DataMember]
    public string? CodeMapFhirPath { get; set; }
    [DataMember]
    public List<NormalizationCodeSystemMap> CodeSystemMaps { get; set; } = [];
    [DataMember]
    public List<string> ExtensionUrls { get; set; } = [];
    [DataMember]
    public int MaxIterations { get; set; } = 15;
    [DataMember]
    public bool SplitOnComma { get; set; }
    [DataMember]
    public Guid? ReuseOperationId { get; set; }
    [DataMember]
    public string? ReuseOperationName { get; set; }
}

[DataContract]
public sealed class GeneratedNormalizationProposal
{
    [DataMember]
    public string SuggestedSuiteName { get; set; } = "";
    [DataMember]
    public string SuggestedSuiteDescription { get; set; } = "";
    [DataMember]
    public string SuggestedSequenceName { get; set; } = "";
    [DataMember]
    public List<GeneratedNormalizationOperationProposal> Operations { get; set; } = [];
    [DataMember]
    public List<ReuseCandidate> Reuse { get; set; } = [];
    [DataMember]
    public List<string> Notes { get; set; } = [];
}

[DataContract]
public sealed class BundleConfigurationProposal
{
    [DataMember]
    public BundleConfigFingerprint Fingerprint { get; set; } = new();
    [DataMember]
    public GeneratedOrmProposal Orm { get; set; } = new();
    [DataMember]
    public GeneratedNormalizationProposal Normalization { get; set; } = new();
    [DataMember]
    public List<string> Summary { get; set; } = [];
    [DataMember]
    public bool CombinedWithPrior { get; set; }
    [DataMember]
    public int SourceCount { get; set; } = 1;
    [DataMember]
    public Guid? RefinedOrmId { get; set; }
    [DataMember]
    public Guid? RefinedSuiteId { get; set; }
}

[DataContract]
public sealed class AnalyzeBundleSource
{
    [DataMember]
    public string? Source { get; set; }
    [DataMember]
    public string? PatientId { get; set; }
    [DataMember]
    public string? BundleJson { get; set; }
    [DataMember]
    public Guid? UploadedBundleId { get; set; }
}

[DataContract]
public sealed class AnalyzeBundleConfigurationRequest
{
    [DataMember]
    public string? Source { get; set; }
    [DataMember]
    public string? PatientId { get; set; }
    [DataMember]
    public string? BundleJson { get; set; }
    [DataMember]
    public Guid? UploadedBundleId { get; set; }
    [DataMember]
    public List<AnalyzeBundleSource>? Sources { get; set; }
    [DataMember]
    public BundleConfigFingerprint? PriorFingerprint { get; set; }
    [DataMember]
    public Guid? RefineOrmId { get; set; }
    [DataMember]
    public Guid? RefineSuiteId { get; set; }
}

[DataContract]
public sealed class ApplyGeneratedOrmRequest
{
    [DataMember]
    public GeneratedOrmProposal Proposal { get; set; } = new();
    [DataMember]
    public Guid? UpdateExistingId { get; set; }
}

[DataContract]
public sealed class ApplyGeneratedNormalizationRequest
{
    [DataMember]
    public GeneratedNormalizationProposal Proposal { get; set; } = new();
    [DataMember]
    public Guid? UpdateExistingSuiteId { get; set; }
}

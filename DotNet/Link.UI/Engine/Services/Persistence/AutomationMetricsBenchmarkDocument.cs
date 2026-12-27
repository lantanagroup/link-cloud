using System.Runtime.Serialization;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace Automation.UI.Services.Persistence;

[BsonIgnoreExtraElements]
[DataContract]
public sealed class AutomationMetricsBenchmarkDocument
{
    [BsonId]
    [DataMember]
    public string Key { get; set; } = string.Empty;

    [BsonRepresentation(BsonType.String)]
    [DataMember]
    public Guid? ScenarioId { get; set; }

    [DataMember]
    public Dictionary<string, ThresholdSpec> Thresholds { get; set; } = new(StringComparer.Ordinal);

    [DataMember]
    public double RegressionPercent { get; set; } = 10;
}

[DataContract]
public sealed class ThresholdSpec
{
    [DataMember]
    public double? Min { get; set; }
    [DataMember]
    public double? Max { get; set; }
}

[DataContract]
public sealed class BenchmarkResultSnapshot
{
    [DataMember]
    public string? Key { get; set; }
    [DataMember]
    public bool Pass { get; set; } = true;
    [DataMember]
    public List<string> Violations { get; set; } = [];
}

[DataContract]
public sealed class RegressionResultSnapshot
{
    [BsonRepresentation(BsonType.String)]
    [DataMember]
    public Guid? PreviousRunId { get; set; }

    [DataMember]
    public List<string> Flags { get; set; } = [];
}

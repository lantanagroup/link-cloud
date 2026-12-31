namespace LantanaGroup.Link.MeasureEvalFirely.Data.Entities;

/// <summary>
/// A measure copied from MeasureEval's Mongo database, with the ELM translated from its CQL.
/// Written only by the import tool.
/// </summary>
public class MeasureDefinition
{
    /// <summary>The measure id, which is the report type in Kafka messages.</summary>
    public required string Id { get; set; }

    /// <summary>The FHIR bundle holding the Measure, its libraries and its value sets.</summary>
    public required string BundleJson { get; set; }

    /// <summary>Hash of the bundle's content. See <see cref="MeasureSourceHash"/>.</summary>
    public required string SourceHash { get; set; }

    public DateTime ImportedDate { get; set; }

    public List<MeasureLibrary> Libraries { get; set; } = [];
}

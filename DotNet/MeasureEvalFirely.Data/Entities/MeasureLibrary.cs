namespace LantanaGroup.Link.MeasureEvalFirely.Data.Entities;

/// <summary>
/// One CQL library of a measure and its ELM.
/// </summary>
public class MeasureLibrary
{
    public required string MeasureDefinitionId { get; set; }

    public required string Name { get; set; }

    public required string Version { get; set; }

    public required string Cql { get; set; }

    public required string ElmJson { get; set; }

    public required string TranslatorVersion { get; set; }

    public required string TranslatorOptions { get; set; }
}

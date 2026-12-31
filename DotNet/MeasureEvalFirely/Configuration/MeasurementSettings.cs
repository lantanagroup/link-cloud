namespace LantanaGroup.Link.MeasureEvalFirely.Configuration;

/// <summary>
/// The measurement of time and memory per evaluation. See dev-docs/measureeval-side-by-side.md.
/// </summary>
public class MeasurementSettings
{
    public const string SectionName = $"{MeasureEvalFirelySettings.SectionName}:Measurement";

    /// <summary>Records contain patient IDs, so this is for test data only.</summary>
    public bool Enabled { get; set; }

    /// <summary>Written to every record, to tell runs apart.</summary>
    public string RunId { get; set; } = string.Empty;

    /// <summary>How many evaluations after the start are marked as warm-up.</summary>
    public int WarmupEvaluations { get; set; }
}

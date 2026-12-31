namespace LantanaGroup.Link.MeasureEvalFirely.Configuration;

public class MeasureEvalFirelySettings
{
    public const string SectionName = "MeasureEvalFirely";

    /// <summary>The name used for configuration labels, telemetry and the service headers on error topics.</summary>
    public const string ServiceName = "MeasureEvalFirely";

    /// <summary>
    /// The one ResourcesNormalized partition this service reads. MeasureEval has to be set to read the other.
    /// See dev-docs/measureeval-side-by-side.md.
    /// </summary>
    public int Partition { get; set; } = 1;

    /// <summary>How often a message is tried before it goes to the error topic, the first try included.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>The wait between two tries. The partition is not read further meanwhile.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
}

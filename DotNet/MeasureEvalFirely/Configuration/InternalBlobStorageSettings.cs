namespace LantanaGroup.Link.MeasureEvalFirely.Configuration;

/// <summary>
/// The container that patient payloads are written to. The same one that Report and MeasureEval use.
/// </summary>
public class InternalBlobStorageSettings
{
    public const string SectionName = "InternalBlobStorage";

    public string ConnectionString { get; set; } = string.Empty;

    public string BlobContainerName { get; set; } = string.Empty;
}

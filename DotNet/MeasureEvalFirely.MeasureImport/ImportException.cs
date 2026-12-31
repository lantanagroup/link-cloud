namespace LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

/// <summary>
/// A problem the user can act on, reported without a stack trace.
/// </summary>
public sealed class ImportException(string message) : Exception(message);

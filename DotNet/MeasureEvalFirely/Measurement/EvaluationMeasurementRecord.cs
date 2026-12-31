namespace LantanaGroup.Link.MeasureEvalFirely.Measurement;

/// <summary>
/// What one evaluation cost. MeasureEval writes the same fields: change them in both.
/// </summary>
/// <param name="Sequence">The number of the evaluation since the service started, from 1.</param>
/// <param name="DurationMicros">From the parsed resources to the finished MeasureReport.</param>
/// <param name="AllocatedBytes">Memory allocated in that time, whether or not it was released again.</param>
/// <param name="ParseMicros">Parsing the resources from JSON, which the duration does not contain.</param>
public sealed record EvaluationMeasurementRecord(
    string RunId,
    string Service,
    string FacilityId,
    string PatientId,
    string Phase,
    string ReportType,
    long Sequence,
    bool Warmup,
    long DurationMicros,
    long AllocatedBytes,
    long ParseMicros,
    int InputResources,
    int OutputResources,
    int InitialPopulationCount);

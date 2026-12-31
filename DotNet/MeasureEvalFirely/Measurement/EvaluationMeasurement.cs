using System.Diagnostics;
using System.Text.Json;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Configuration;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.MeasureEvalFirely.Measurement;

/// <summary>
/// Logs the time and memory of each evaluation, when switched on. MeasureEval has a class of the same name that
/// measures the same section of its work.
/// </summary>
public class EvaluationMeasurement(IOptions<MeasurementSettings> settings, ILogger<EvaluationMeasurement> logger)
{
    /// <summary>Starts the log message, followed by the record as JSON.</summary>
    public const string Marker = "EVALUATION_MEASUREMENT";

    private readonly MeasurementSettings _settings = settings.Value;
    private long _sequence;

    public bool IsEnabled => _settings.Enabled;

    /// <summary>
    /// Runs the evaluation, and measures it when that is switched on.
    /// </summary>
    /// <param name="evaluate">The evaluation alone, without loading the measure or storing the result.</param>
    /// <param name="status">The patient.</param>
    /// <param name="reportType">The measure.</param>
    /// <param name="phase">The phase the evaluation belongs to.</param>
    /// <param name="inputResources">How many resources are evaluated.</param>
    /// <param name="parseTime">What parsing these resources took.</param>
    public MeasureReport Run(
        Func<MeasureReport> evaluate,
        PatientEvaluationStatus status,
        string reportType,
        QueryType phase,
        int inputResources,
        TimeSpan parseTime)
    {
        if (!IsEnabled)
        {
            return evaluate();
        }

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        var started = Stopwatch.GetTimestamp();
        var report = evaluate();
        var duration = Stopwatch.GetElapsedTime(started);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        var sequence = Interlocked.Increment(ref _sequence);
        var record = new EvaluationMeasurementRecord(
            _settings.RunId,
            MeasureEvalFirelySettings.ServiceName,
            status.FacilityId,
            status.PatientId,
            phase.ToString(),
            reportType,
            sequence,
            sequence <= _settings.WarmupEvaluations,
            (long)duration.TotalMicroseconds,
            allocated,
            (long)parseTime.TotalMicroseconds,
            inputResources,
            report.Contained.Count,
            ReportabilityRule.InitialPopulationCount(report));

        // JSON escapes line breaks, so an ID cannot forge a log entry.
        logger.LogInformation("{Marker:l} {Record:l}", Marker, JsonSerializer.Serialize(record, JsonSerializerOptions.Web));
        return report;
    }
}

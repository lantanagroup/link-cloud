using Hl7.Cql.Fhir;
using Hl7.Cql.Primitives;
using Hl7.Cql.Runtime;
using Hl7.Fhir.Model;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// Evaluates one patient against a compiled measure.
/// </summary>
public static class MeasureEvaluator
{
    private static readonly FhirCqlContextOptions Options = new()
    {
        // Many definitions use the initial population. Without this it would be evaluated again for each of them.
        EvaluationCache = EvaluationCacheProfile.Sequential,

        // The same dates are compared by several definitions. For a patient with 180 results this cut the time by
        // about a fifth and the memory allocated by a third.
        HoldConvertedDateTimeValues = true
    };

    /// <summary>
    /// Evaluates the initial population and all supplemental data. Everything the measurement counts happens in this
    /// call: no part of the result is left to be computed when it is read.
    /// </summary>
    /// <param name="measure">The measure to evaluate.</param>
    /// <param name="periodStart">The start of the measurement period, in UTC.</param>
    /// <param name="periodEnd">The end of the measurement period, in UTC. Included in the period.</param>
    /// <param name="patientId">The patient whose resources these are.</param>
    /// <param name="resources">The patient's resources. Empty list entries are removed from them.</param>
    public static MeasureReport Evaluate(
        CompiledMeasure measure,
        DateTime periodStart,
        DateTime periodEnd,
        string patientId,
        IReadOnlyCollection<Resource> resources)
    {
        var bundle = new Bundle { Type = Bundle.BundleType.Collection };
        bundle.Entry.Capacity = resources.Count;
        foreach (var resource in resources)
        {
            EmptyListEntryRemover.RemoveFrom(resource);
            bundle.Entry.Add(new Bundle.EntryComponent { Resource = resource });
        }

        var context = FhirCqlContext.ForBundle(
            bundle,
            new Dictionary<string, object>
            {
                ["Measurement Period"] = new CqlInterval<CqlDateTime>(ToCql(periodStart), ToCql(periodEnd), true, true)
            },
            measure.ValueSets,
            options: Options);

        var report = new MeasureReportBuilder(measure.Measure, patientId, periodStart, periodEnd);
        report.AddPopulation(measure.Measure.Group[0].Population[0], measure.InitialPopulation.Invoke(context));
        foreach (var data in measure.SupplementalData)
        {
            report.AddSupplementalData(data, data.Definition.Invoke(context));
        }

        return report.Build();
    }

    private static CqlDateTime ToCql(DateTime utc)
    {
        return new CqlDateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, utc.Second, utc.Millisecond, 0, 0);
    }
}

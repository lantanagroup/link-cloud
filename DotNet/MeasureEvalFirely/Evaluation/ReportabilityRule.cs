using Hl7.Fhir.Model;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// A patient is reportable when the initial population holds at least one result.
/// </summary>
public static class ReportabilityRule
{
    private const string PopulationSystem = "http://terminology.hl7.org/CodeSystem/measure-population";
    private const string InitialPopulationCode = "initial-population";

    public static bool IsReportable(MeasureReport report)
    {
        return InitialPopulationCount(report) > 0;
    }

    public static int InitialPopulationCount(MeasureReport report)
    {
        return report.Group.SelectMany(group => group.Population)
                     .Where(population => IsInitialPopulation(population.Code))
                     .Sum(population => population.Count ?? 0);
    }

    public static bool IsInitialPopulation(CodeableConcept? code)
    {
        return code?.Coding.Any(coding => coding is { System: PopulationSystem, Code: InitialPopulationCode }) == true;
    }
}

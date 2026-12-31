using System.Collections;
using Hl7.Fhir.Model;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// Builds the individual MeasureReport that MeasureEval's engine builds: the population count, and every resource
/// returned by the supplemental data definitions, contained and referenced.
/// </summary>
public sealed class MeasureReportBuilder
{
    private const string Profile = "http://hl7.org/fhir/us/davinci-deqm/StructureDefinition/indv-measurereport-deqm";
    private const string DescriptionUrl = "http://hl7.org/fhir/StructureDefinition/measurereport-populationDescription";
    private const string CriteriaUrl = "http://hl7.org/fhir/StructureDefinition/cqf-criteriaReference";
    private const string SupplementalDataUrl =
        "http://hl7.org/fhir/5.0/StructureDefinition/extension-MeasureReport.supplementalData";

    private readonly MeasureReport _report;
    private readonly Dictionary<(string Type, string Id), ResourceReference> _references = [];

    public MeasureReportBuilder(Measure measure, string patientId, DateTime periodStart, DateTime periodEnd)
    {
        _report = new MeasureReport
        {
            Id = Guid.NewGuid().ToString(),
            Meta = new Meta { Profile = [Profile] },
            Status = MeasureReport.MeasureReportStatus.Complete,
            Type = MeasureReport.MeasureReportType.Individual,
            Measure = measure.Version is null ? measure.Url : $"{measure.Url}|{measure.Version}",
            Subject = new ResourceReference($"Patient/{patientId}"),
            DateElement = new FhirDateTime(DateTimeOffset.UtcNow),
            Period = new Period(ToFhir(periodStart), ToFhir(periodEnd))
        };
        AddDescription(_report, measure.Description);
    }

    /// <summary>
    /// Adds the population, counted from what its definition returned.
    /// </summary>
    public void AddPopulation(Measure.PopulationComponent population, object? result)
    {
        var counted = new MeasureReport.PopulationComponent
        {
            ElementId = population.ElementId,
            Code = population.Code,
            Count = Count(result)
        };
        AddDescription(counted, population.Description);
        _report.Group.Add(new MeasureReport.GroupComponent { Population = [counted] });
    }

    /// <summary>
    /// Adds the resources that a supplemental data definition returned. A resource that an earlier definition also
    /// returned is kept once, as that definition returned it, and its reference names both definitions.
    /// </summary>
    public void AddSupplementalData(SupplementalData data, object? result)
    {
        // Reading the result here also runs any part of it that the engine left for later.
        foreach (var item in Items(result))
        {
            if (item is not Resource resource)
            {
                throw new NotSupportedException($"{data.Id} returned a {item.GetType().Name}. Only resources are supported.");
            }

            var key = (resource.TypeName, resource.Id!);
            if (!_references.TryGetValue(key, out var reference))
            {
                reference = new ResourceReference($"#{resource.Id}");
                _references.Add(key, reference);
                _report.Contained.Add(resource);
                _report.Extension.Add(new Extension(SupplementalDataUrl, reference));
            }

            reference.Extension.Add(new Extension(CriteriaUrl, new FhirString(data.Id)));
            AddDescription(reference, data.Description);
        }
    }

    public MeasureReport Build()
    {
        return _report;
    }

    private static int Count(object? result)
    {
        return result switch
        {
            bool isMember => isMember ? 1 : 0,
            _ => Items(result).Count()
        };
    }

    private static IEnumerable<object> Items(object? result)
    {
        return result switch
        {
            null => [],
            IEnumerable list and not string and not Resource => list.Cast<object?>().OfType<object>(),
            _ => [result]
        };
    }

    private static void AddDescription(IExtendable element, string? description)
    {
        if (!string.IsNullOrEmpty(description))
        {
            element.Extension.Add(new Extension(DescriptionUrl, new FhirString(description)));
        }
    }

    private static FhirDateTime ToFhir(DateTime utc)
    {
        return new FhirDateTime(new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)));
    }
}

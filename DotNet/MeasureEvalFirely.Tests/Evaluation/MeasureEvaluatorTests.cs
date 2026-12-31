using System.Text.Json;
using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

[Collection(CompiledMeasureCollection.Name)]
public class MeasureEvaluatorTests(CompiledMeasureFixture fixture)
{
    public static TheoryData<string> Cases => new(ReferenceData.Cases());

    /// <summary>
    /// The whole report has to match, contained resources included. Only the report's own id and date, and the order
    /// of resources, may differ: the Java engine returns them in no fixed order.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Evaluate_ReturnsTheReportThatMeasureEvalReturns(string name)
    {
        var report = Evaluate(ReferenceData.ReadInput(name), PatientId(name));

        var expected = Normalize(ReferenceData.ReadJavaReport(name));
        var actual = Normalize(JsonSerializer.Serialize(report, LinkFhirSerializerOptions.ForFhirLenientSerialization));

        Assert.NotEmpty(expected.Contained);
        Assert.Equal(expected.Contained.Keys, actual.Contained.Keys);
        Assert.All(expected.Contained, pair => Assert.Equal(pair.Value, actual.Contained[pair.Key]));
        Assert.Equal(expected.References, actual.References);
        Assert.Equal(expected.Rest, actual.Rest);
        Assert.True(ReportabilityRule.IsReportable(report));
    }

    [Fact]
    public void Evaluate_IsNotReportable_WhenNoEncounterIsInThePeriod()
    {
        var name = ReferenceData.Cases().First(name => name.EndsWith(".initial.json"));

        var report = MeasureEvaluator.Evaluate(
            fixture.Measure,
            ReferenceData.PeriodStart.AddYears(-10),
            ReferenceData.PeriodEnd.AddYears(-10),
            PatientId(name),
            ReferenceData.ReadInput(name));

        Assert.False(ReportabilityRule.IsReportable(report));
        Assert.Equal(0, report.Group.Single().Population.Single().Count);
    }

    [Fact]
    public void Evaluate_RemovesEmptyListEntries()
    {
        var name = ReferenceData.Cases().First(name => name.EndsWith(".supplemental.json"));
        var resources = ReferenceData.ReadInput(name);
        var patient = resources.OfType<Patient>().Single();
        patient.Name[0].GivenElement.Add(new FhirString());
        var given = patient.Name[0].GivenElement.Count;

        var report = Evaluate(resources, PatientId(name));

        Assert.Equal(given - 1, report.Contained.OfType<Patient>().Single().Name[0].GivenElement.Count);
    }

    [Fact]
    public void Evaluate_KeepsTheTrailingZerosOfMeasuredValues()
    {
        var name = ReferenceData.Cases().First(name => name.EndsWith(".supplemental.json"));
        var resources = ReferenceData.ReadInput(name);
        var observation = resources.OfType<Observation>().First(observation => observation.Value is Quantity);
        ((Quantity)observation.Value!).Value = 5.00m;

        var report = Evaluate(resources, PatientId(name));

        var returned = report.Contained.OfType<Observation>().Single(item => item.Id == $"LCR-{observation.Id}");
        Assert.Contains("\"value\":5.00", JsonSerializer.Serialize<Resource>(returned, LinkFhirSerializerOptions.ForFhirLenientSerialization));
    }

    private MeasureReport Evaluate(IReadOnlyCollection<Resource> resources, string patientId)
    {
        return MeasureEvaluator.Evaluate(
            fixture.Measure, ReferenceData.PeriodStart, ReferenceData.PeriodEnd, patientId, resources);
    }

    private static string PatientId(string name)
    {
        return name.StartsWith("Patient") ? name.Split('.')[0] : "Patient-2bde0cec-001";
    }

    private static NormalizedReport Normalize(string json)
    {
        var report = JsonNode.Parse(json)!.AsObject();
        report.Remove("id");
        report.Remove("date");

        // HAPI leaves these two out of contained resources when it writes a report. The .mr file has them.
        foreach (var resource in report["contained"]!.AsArray())
        {
            resource!["meta"]?.AsObject().Remove("versionId");
            resource["meta"]?.AsObject().Remove("lastUpdated");
        }

        var contained = report["contained"]!.AsArray()
                                            .ToDictionary(resource => $"{resource!["resourceType"]}/{resource["id"]}", CanonicalJson.Write);
        report.Remove("contained");

        var extensions = report["extension"]!.AsArray();
        var supplementalData = extensions.Where(extension => extension!["valueReference"] is not null).ToList();
        foreach (var extension in supplementalData)
        {
            extensions.Remove(extension);
        }

        return new NormalizedReport(
            new SortedDictionary<string, string>(contained, StringComparer.Ordinal),
            supplementalData.Select(CanonicalJson.Write).Order(StringComparer.Ordinal).ToList(),
            CanonicalJson.Write(report));
    }

    private sealed record NormalizedReport(SortedDictionary<string, string> Contained, List<string> References, string Rest);
}

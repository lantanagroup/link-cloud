using System.Text.Json;
using System.Text.Json.Nodes;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using LantanaGroup.Link.MeasureEvalFirely.Services;
using LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Services;

[Collection(CompiledMeasureCollection.Name)]
public class PatientPayloadTests(CompiledMeasureFixture fixture)
{
    public static TheoryData<string> Patients =>
        new(ReferenceData.Cases().Where(name => name.StartsWith("Patient") && name.EndsWith(".supplemental.json"))
                         .Select(name => name.Split('.')[0]));

    /// <summary>
    /// The .mr files came from the pipeline, so unlike the reports from the REST endpoint they show every property.
    /// </summary>
    [Theory]
    [MemberData(nameof(Patients))]
    public void Write_ReturnsTheFileThatMeasureEvalStores(string patientId)
    {
        var report = MeasureEvaluator.Evaluate(
            fixture.Measure,
            ReferenceData.PeriodStart,
            ReferenceData.PeriodEnd,
            patientId,
            ReferenceData.ReadInput($"{patientId}.supplemental.json"));

        var expected = Parse(ReferenceData.ReadJavaPayload(patientId));
        var actual = Parse(PatientPayload.Write(report));

        Assert.Equal(expected.Report, actual.Report);
        Assert.Equal(expected.Resources.Keys, actual.Resources.Keys);
        Assert.All(expected.Resources, pair => Assert.Equal(pair.Value, actual.Resources[pair.Key]));
    }

    [Fact]
    public void Write_LeavesAReferenceThatCouldMeanTwoResources()
    {
        var report = new MeasureReport
        {
            Id = "report",
            Contained = [new Observation { Id = "LCR-1" }, new Condition { Id = "LCR-1" }, new Patient { Id = "LCR-2" }],
            Extension = [new Extension("url", new ResourceReference("#LCR-1")), new Extension("url", new ResourceReference("#LCR-2"))]
        };

        var lines = PatientPayload.Write(report).Split('\n');

        Assert.Equal(["MeasureReport/report", "Observation/1", "Condition/1", "Patient/2", ""], lines.Where((_, index) => index % 2 == 0));
        Assert.Equal(["#LCR-1", "Patient/2"], report.Extension.Select(extension => ((ResourceReference)extension.Value!).Reference));
        Assert.Equal(["Observation/1", "Condition/1", "Patient/2"], report.EvaluatedResource.Select(reference => reference.Reference));
        Assert.Empty(report.Contained);
    }

    [Theory]
    [InlineData("http://azurite:10000/devstoreaccount1/internal/folder/patient-1.mr", "folder/patient-1.mr")]
    [InlineData("https://account.blob.core.windows.net/internal/a%20b/patient-1.mr", "a b/patient-1.mr")]
    [InlineData("folder/patient-1.mr", "folder/patient-1.mr")]
    public void GetBlobName_RemovesEverythingUpToTheContainer(string address, string expected)
    {
        Assert.Equal(expected, PatientPayloadStore.GetBlobName(address, "internal"));
    }

    private static (string Report, SortedDictionary<string, string> Resources) Parse(string payload)
    {
        Assert.EndsWith("\n", payload);
        var lines = payload.TrimEnd('\n').Split('\n');
        Assert.StartsWith("MeasureReport/", lines[0]);

        var report = JsonNode.Parse(lines[1])!.AsObject();
        report.Remove("id");
        report.Remove("date");
        report["evaluatedResource"] = Sort(report["evaluatedResource"]!.AsArray());
        report["extension"] = Sort(report["extension"]!.AsArray());

        var resources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        for (var index = 2; index < lines.Length; index += 2)
        {
            resources.Add(lines[index], CanonicalJson.Write(JsonNode.Parse(lines[index + 1])));
        }

        return (CanonicalJson.Write(report), resources);
    }

    private static JsonArray Sort(JsonArray list)
    {
        return new JsonArray(list.Select(CanonicalJson.Write).Order(StringComparer.Ordinal).Select(item => JsonNode.Parse(item)).ToArray());
    }
}

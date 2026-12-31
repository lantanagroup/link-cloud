using System.Text.Json.Nodes;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

public class CompiledMeasureTests
{
    [Fact]
    public void Compile_Throws_WhenAValueSetIsMissing()
    {
        var measure = ReferenceData.ReadMeasure();
        var bundle = JsonNode.Parse(measure.BundleJson)!;
        var entries = bundle["entry"]!.AsArray();
        var valueSet = entries.First(entry => entry!["resource"]!["resourceType"]!.GetValue<string>() == "ValueSet")!;
        entries.Remove(valueSet);
        measure.BundleJson = bundle.ToJsonString();

        var exception = Assert.Throws<InvalidOperationException>(
            () => CompiledMeasure.Compile(measure, NullLoggerFactory.Instance));

        Assert.Contains(valueSet["resource"]!["url"]!.GetValue<string>(), exception.Message);
    }
}

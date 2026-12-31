using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

public class MeasureReportBuilderTests
{
    private static readonly SupplementalData First = new("first", "First", null!);
    private static readonly SupplementalData Second = new("second", "Second", null!);

    [Fact]
    public void AddSupplementalData_KeepsTheFirstCopy_AndNamesEveryDefinition()
    {
        var kept = new Observation { Id = "LCR-1" };
        var builder = CreateBuilder();

        builder.AddSupplementalData(First, new[] { kept });
        builder.AddSupplementalData(Second, new[] { new Observation { Id = "LCR-1" } });

        var report = builder.Build();
        Assert.Same(kept, Assert.Single(report.Contained));
        var reference = Assert.IsType<ResourceReference>(Assert.Single(report.Extension).Value);
        Assert.Equal("#LCR-1", reference.Reference);
        Assert.Equal(["first", "First", "second", "Second"], reference.Extension.Select(extension => extension.Value!.ToString()));
    }

    [Fact]
    public void AddSupplementalData_KeepsResourcesOfDifferentTypes_WithTheSameId()
    {
        var builder = CreateBuilder();

        builder.AddSupplementalData(First, new Resource[] { new Observation { Id = "LCR-1" }, new Condition { Id = "LCR-1" } });

        Assert.Equal(2, builder.Build().Contained.Count);
    }

    [Fact]
    public void AddSupplementalData_AcceptsNothingAndASingleResource()
    {
        var builder = CreateBuilder();

        builder.AddSupplementalData(First, null);
        builder.AddSupplementalData(Second, new Patient { Id = "LCR-1" });

        Assert.Single(builder.Build().Contained);
    }

    [Fact]
    public void AddSupplementalData_Throws_WhenTheResultIsNotAResource()
    {
        Assert.Throws<NotSupportedException>(() => CreateBuilder().AddSupplementalData(First, new[] { "text" }));
    }

    [Fact]
    public void AddPopulation_CountsResults()
    {
        Assert.Equal(2, CountOf(new[] { new Encounter(), new Encounter() }));
        Assert.Equal(0, CountOf(Array.Empty<Encounter>()));
        Assert.Equal(0, CountOf(null));
        Assert.Equal(1, CountOf(true));
        Assert.Equal(0, CountOf(false));
    }

    private static int? CountOf(object? result)
    {
        var builder = CreateBuilder();
        builder.AddPopulation(new Measure.PopulationComponent { Code = new CodeableConcept() }, result);
        return builder.Build().Group.Single().Population.Single().Count;
    }

    private static MeasureReportBuilder CreateBuilder()
    {
        return new MeasureReportBuilder(
            new Measure { Url = "http://example.org/Measure/test" }, "patient", ReferenceData.PeriodStart, ReferenceData.PeriodEnd);
    }
}

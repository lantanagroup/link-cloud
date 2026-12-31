using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

public class EmptyListEntryRemoverTests
{
    [Fact]
    public void RemoveFrom_RemovesOnlyEntriesWithNothingInThem()
    {
        var withId = new FhirString { ElementId = "a" };
        var withExtension = new FhirString { Extension = [new Extension("http://example.org", new FhirBoolean(true))] };
        var patient = new Patient
        {
            Name = [new HumanName { GivenElement = [new FhirString(), new FhirString("Ann"), withId, new FhirString(""), withExtension] }]
        };

        var removed = EmptyListEntryRemover.RemoveFrom(patient);

        Assert.Equal(2, removed);
        Assert.Equal(["Ann", null, null], patient.Name[0].GivenElement.Select(given => given.Value));
    }

    [Fact]
    public void RemoveFrom_ReachesExtensionsAndContainedResources()
    {
        var patient = new Patient
        {
            Extension = [new Extension("http://example.org", new HumanName { GivenElement = [new FhirString()] })],
            Contained = [new Patient { Address = [new Address { LineElement = [new FhirString(), new FhirString("1 Main")] }] }]
        };

        Assert.Equal(2, EmptyListEntryRemover.RemoveFrom(patient));
        Assert.Single(((Patient)patient.Contained[0]).Address[0].LineElement);
    }
}

using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Evaluation;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests.Evaluation;

public class ValueSetProviderTests
{
    private const string Url = "http://example.org/ValueSet/test";

    [Fact]
    public void Load_ReadsNestedExpansion_AndSkipsAbstractEntries()
    {
        var valueSets = ValueSetProvider.Load([new ValueSet
        {
            Url = Url,
            Expansion = new ValueSet.ExpansionComponent
            {
                Contains =
                [
                    new ValueSet.ContainsComponent
                    {
                        Code = "group", System = "s", Abstract = true,
                        Contains = [new ValueSet.ContainsComponent { Code = "nested", System = "s" }]
                    },
                    new ValueSet.ContainsComponent { Code = "top", System = "s" }
                ]
            }
        }]);

        Assert.True(valueSets.IsCodeInValueSet(Url, "nested", "s"));
        Assert.True(valueSets.IsCodeInValueSet(Url, "top", "s"));
        Assert.False(valueSets.IsCodeInValueSet(Url, "group", "s"));
        Assert.False(valueSets.IsCodeInValueSet(Url, "top", "other"));
    }

    [Fact]
    public void Load_ReadsCodeList_WhenThereIsNoExpansion()
    {
        var valueSets = ValueSetProvider.Load([WithInclude(new ValueSet.ConceptSetComponent
        {
            System = "s", Concept = [new ValueSet.ConceptReferenceComponent { Code = "IMP" }]
        })]);

        Assert.True(valueSets.IsCodeInValueSet(Url, "IMP", "s"));
    }

    [Fact]
    public void Load_Throws_WhenCodesCannotBeListed()
    {
        // The whole code system.
        Assert.Throws<NotSupportedException>(() => ValueSetProvider.Load([WithInclude(new ValueSet.ConceptSetComponent { System = "s" })]));
        Assert.Throws<NotSupportedException>(() => ValueSetProvider.Load([new ValueSet { Url = Url }]));
    }

    private static ValueSet WithInclude(ValueSet.ConceptSetComponent include)
    {
        return new ValueSet { Url = Url, Compose = new ValueSet.ComposeComponent { Include = [include] } };
    }
}

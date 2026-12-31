using Hl7.Cql.Primitives;
using Hl7.Cql.ValueSets;
using Hl7.Fhir.Model;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// Loads the value sets of a measure bundle. Uses a value set's expansion, or its code list when it has none.
/// </summary>
public static class ValueSetProvider
{
    public static HashValueSetDictionary Load(IEnumerable<ValueSet> valueSets)
    {
        var dictionary = new HashValueSetDictionary();
        foreach (var valueSet in valueSets)
        {
            var codes = valueSet.Expansion is { Contains.Count: > 0 } expansion
                ? Flatten(expansion.Contains)
                : ReadCodeLists(valueSet);
            dictionary.Add(valueSet.Url!, codes.ToList());
        }

        return dictionary;
    }

    private static IEnumerable<CqlCode> Flatten(IEnumerable<ValueSet.ContainsComponent> contains)
    {
        foreach (var item in contains)
        {
            // An abstract entry only groups the ones below it.
            if (item.Code is not null && item.Abstract != true)
            {
                yield return new CqlCode(item.Code, item.System, null, item.Display);
            }

            foreach (var code in Flatten(item.Contains))
            {
                yield return code;
            }
        }
    }

    private static IEnumerable<CqlCode> ReadCodeLists(ValueSet valueSet)
    {
        // Anything but explicit codes needs a terminology service. Leaving codes out would change results unnoticed.
        if (valueSet.Compose is not { Include.Count: > 0 } compose
            || compose.Exclude.Count > 0
            || compose.Include.Any(include => include.Concept.Count == 0 || include.Filter.Count > 0 || include.ValueSet.Any()))
        {
            throw new NotSupportedException($"Value set {valueSet.Url} has no expansion and is not a plain list of codes.");
        }

        return compose.Include.SelectMany(
            include => include.Concept.Select(concept => new CqlCode(concept.Code, include.System, null, concept.Display)));
    }
}

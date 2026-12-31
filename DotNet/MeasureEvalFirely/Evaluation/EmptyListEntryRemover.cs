using System.Collections;
using Hl7.Fhir.Model;

namespace LantanaGroup.Link.MeasureEvalFirely.Evaluation;

/// <summary>
/// Removes empty entries from repeating primitive elements, such as a blank given name, as MeasureEval does. Such an
/// entry has no value, no id and no extension. See dev-docs/measureeval-empty-list-entries.md.
/// </summary>
public static class EmptyListEntryRemover
{
    /// <summary>
    /// Changes the element in place, at any depth. Returns the number of entries removed.
    /// </summary>
    public static int RemoveFrom(Base element)
    {
        var removed = 0;
        List<IList>? emptied = null;
        foreach (var child in element.EnumerateElements())
        {
            switch (child.Value)
            {
                // Extensions on a primitive are not walked, as in MeasureEval.
                case PrimitiveType:
                    break;
                case Base single:
                    removed += RemoveFrom(single);
                    break;
                case IList list:
                    var hasEmptyEntry = false;
                    foreach (var item in list)
                    {
                        if (item is PrimitiveType primitive)
                        {
                            hasEmptyEntry |= IsEmpty(primitive);
                        }
                        else if (item is Base complex)
                        {
                            removed += RemoveFrom(complex);
                        }
                    }

                    if (hasEmptyEntry)
                    {
                        (emptied ??= []).Add(list);
                    }
                    break;
            }
        }

        // Not while the elements are being enumerated.
        foreach (var list in emptied ?? [])
        {
            for (var index = list.Count - 1; index >= 0; index--)
            {
                if (IsEmpty((PrimitiveType)list[index]!))
                {
                    list.RemoveAt(index);
                    removed++;
                }
            }
        }

        return removed;
    }

    private static bool IsEmpty(PrimitiveType primitive)
    {
        return primitive.ElementId is null
               && !primitive.HasExtensions()
               && primitive.JsonValue is (null or "");
    }
}

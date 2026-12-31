using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LantanaGroup.Link.MeasureEvalFirely.Tests;

/// <summary>
/// Writes FHIR JSON so that two serializers' output for the same content is the same text.
/// </summary>
public static partial class CanonicalJson
{
    /// <summary>
    /// Sorts properties, and writes times in UTC with milliseconds: "Z" and "+00:00" are the same instant. Trailing
    /// zeros of numbers are dropped, because the saved evaluation input lost them. That they survive an evaluation has
    /// a test of its own.
    /// </summary>
    public static string Write(JsonNode? node)
    {
        return Canonicalize(node)?.ToJsonString() ?? "null";
    }

    private static JsonNode? Canonicalize(JsonNode? node)
    {
        return node switch
        {
            JsonObject item => new JsonObject(item.OrderBy(property => property.Key, StringComparer.Ordinal)
                                                  .Select(property => KeyValuePair.Create(property.Key, Canonicalize(property.Value)))),
            JsonArray list => new JsonArray(list.Select(Canonicalize).ToArray()),
            JsonValue value when value.GetValueKind() == JsonValueKind.String && Time().IsMatch(value.GetValue<string>()) =>
                DateTimeOffset.Parse(value.GetValue<string>(), CultureInfo.InvariantCulture)
                              .UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            JsonValue value when value.GetValueKind() == JsonValueKind.Number =>
                JsonValue.Create(value.GetValue<decimal>() / 1.0000000000000000000000000000m),
            _ => node?.DeepClone()
        };
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)$")]
    private static partial Regex Time();
}

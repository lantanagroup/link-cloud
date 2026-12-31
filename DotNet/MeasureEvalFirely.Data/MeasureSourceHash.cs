using System.Security.Cryptography;
using System.Text.Json;

namespace LantanaGroup.Link.MeasureEvalFirely.Data;

/// <summary>
/// Hashes a measure bundle by content, so that the copies in Mongo and SQL Server can be compared.
/// </summary>
public static class MeasureSourceHash
{
    /// <summary>
    /// Ignores property order and white space, which a copy may change. Every value counts, the CQL included.
    /// </summary>
    public static string Compute(string bundleJson)
    {
        using var document = JsonDocument.Parse(bundleJson);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteSorted(document.RootElement, writer);
        }

        return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
    }

    private static void WriteSorted(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteSorted(property.Value, writer);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteSorted(item, writer);
                }
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }
}

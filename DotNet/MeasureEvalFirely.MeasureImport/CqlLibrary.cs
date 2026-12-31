using System.Text;
using System.Text.Json;

namespace LantanaGroup.Link.MeasureEvalFirely.MeasureImport;

/// <summary>
/// A CQL library found in a measure bundle.
/// </summary>
public sealed record CqlLibrary(string Name, string Version, string Cql)
{
    /// <summary>The name under which the translator finds a library that another one includes.</summary>
    public string FileName => $"{Name}-{Version}";

    /// <summary>
    /// Returns every library in the bundle. Contained libraries are left out: they describe the measure's data
    /// requirements and hold no CQL.
    /// </summary>
    public static IReadOnlyList<CqlLibrary> ReadAll(string bundleJson)
    {
        using var bundle = JsonDocument.Parse(bundleJson);
        var libraries = bundle.RootElement.GetProperty("entry").EnumerateArray()
                              .Select(entry => entry.GetProperty("resource"))
                              .Where(resource => resource.GetProperty("resourceType").GetString() == "Library")
                              .Select(Read)
                              .ToList();

        return libraries.Count > 0 ? libraries : throw new ImportException("The measure bundle has no libraries.");
    }

    private static CqlLibrary Read(JsonElement library)
    {
        var name = library.GetProperty("name").GetString()!;
        var version = library.GetProperty("version").GetString()!;

        // Both become part of a file name.
        if ((name + version).IndexOfAny(['/', '\\', ':']) >= 0)
        {
            throw new ImportException($"Library '{name}' version '{version}' has a character that a file name cannot hold.");
        }

        foreach (var content in library.GetProperty("content").EnumerateArray())
        {
            if (content.GetProperty("contentType").GetString() == "text/cql")
            {
                return new CqlLibrary(name, version, Encoding.UTF8.GetString(content.GetProperty("data").GetBytesFromBase64()));
            }
        }

        throw new ImportException($"Library '{name}' has no CQL.");
    }
}

using System.Text;
using System.Text.Json;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Shared.Application.SerDes;

namespace LantanaGroup.Link.MeasureEvalFirely.Services;

/// <summary>
/// The content of a patient's .mr file: for each resource a line with its type and id and a line with its JSON, the
/// MeasureReport first.
/// </summary>
public static class PatientPayload
{
    private const string ContainedIdPrefix = "LCR-";

    /// <summary>
    /// Writes a report. Its contained resources become resources of their own: they get their original ids back, and
    /// the report refers to them by type and id. The report is changed by this.
    /// </summary>
    public static string Write(MeasureReport report)
    {
        var contained = report.Contained;

        // An id is unique within a type only. A "#id" that could mean two resources is left as it is, as MeasureEval does.
        var referencesById = contained.GroupBy(resource => resource.Id!)
                                      .Where(group => group.Count() == 1)
                                      .ToDictionary(group => $"#{group.Key}", group => CreateReference(group.Single()));
        foreach (var reference in report.Extension.Select(extension => extension.Value).OfType<ResourceReference>())
        {
            if (reference.Reference is { } id && referencesById.TryGetValue(id, out var resolved))
            {
                reference.Reference = resolved;
            }
        }

        report.EvaluatedResource = contained.Select(resource => new ResourceReference(CreateReference(resource))).ToList();
        report.Contained = [];

        var content = new StringBuilder();
        Append(content, report);
        foreach (var resource in contained)
        {
            resource.Id = RestoreId(resource.Id!);
            Append(content, resource);
        }

        return content.ToString();
    }

    private static void Append(StringBuilder content, Resource resource)
    {
        content.Append(resource.TypeName).Append('/').Append(resource.Id).Append('\n');
        content.Append(JsonSerializer.Serialize(resource, LinkFhirSerializerOptions.ForFhirLenientSerialization)).Append('\n');
    }

    private static string CreateReference(Resource resource)
    {
        return $"{resource.TypeName}/{RestoreId(resource.Id!)}";
    }

    private static string RestoreId(string id)
    {
        return id.StartsWith(ContainedIdPrefix, StringComparison.OrdinalIgnoreCase) ? id[ContainedIdPrefix.Length..] : id;
    }
}

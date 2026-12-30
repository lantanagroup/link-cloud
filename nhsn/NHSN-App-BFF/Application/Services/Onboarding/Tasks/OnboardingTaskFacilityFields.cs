using System.Text.Json;
using System.Text.Json.Nodes;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

public static class OnboardingTaskFacilityFields
{
    public static JsonElement WithFacilityFields(JsonElement values, NhsnFacility facility) =>
        Replace(WithVendor(values, facility.Vendor), NhsnAppConstants.Facility.FacilityName, facility.FacilityName);

    public static JsonElement WithVendor(JsonElement values, EhrVendor? vendor) =>
        Replace(values, NhsnAppConstants.Facility.Vendor, vendor?.ToString());

    public static TaskEvaluation EvaluateDraft(IOnboardingTaskHandler handler, string draftJson, EhrVendor? vendor)
    {
        if (handler.Key != OnboardingTaskKey.Poi)
        {
            return handler.EvaluateDraft(draftJson);
        }

        try
        {
            using var document = JsonDocument.Parse(draftJson);
            return handler.Evaluate(WithVendor(document.RootElement, vendor));
        }
        catch (JsonException)
        {
            return handler.EvaluateDraft(draftJson);
        }
    }

    private static JsonElement Replace(JsonElement values, string property, string? value)
    {
        if (values.ValueKind != JsonValueKind.Object)
        {
            return values;
        }

        var node = JsonNode.Parse(values.GetRawText())!.AsObject();
        foreach (var key in node.Select(entry => entry.Key)
                     .Where(key => string.Equals(key, property, StringComparison.OrdinalIgnoreCase))
                     .ToList())
        {
            node.Remove(key);
        }

        if (value is not null)
        {
            node[property] = value;
        }

        return JsonSerializer.SerializeToElement(node, OnboardingTaskJson.Options);
    }
}

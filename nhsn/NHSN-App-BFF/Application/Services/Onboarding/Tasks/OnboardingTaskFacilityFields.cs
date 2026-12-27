using System.Text.Json;
using System.Text.Json.Nodes;
using LantanaGroup.Link.Nhsn.App.Bff.Application.Interfaces.Services;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Entities;
using LantanaGroup.Link.Nhsn.App.Bff.Domain.Enums;
using LantanaGroup.Link.Nhsn.App.Bff.Settings;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The values a task shares with the facility itself: the EHR vendor and the facility name belong to
// the facility, not to the client, so whatever the client sent for them is replaced before a handler
// evaluates the values. Patients of Interest also has a different shape for each vendor.
public static class OnboardingTaskFacilityFields
{
    // The values with the facility's vendor and stored name in place of whatever was sent.
    public static JsonElement WithFacilityFields(JsonElement values, NhsnFacility facility) =>
        Replace(WithVendor(values, facility.Vendor), NhsnAppConstants.Facility.FacilityName, facility.FacilityName);

    public static JsonElement WithVendor(JsonElement values, EhrVendor? vendor) =>
        Replace(values, NhsnAppConstants.Facility.Vendor, vendor?.ToString());

    // A stored draft re-evaluated with the current vendor, which can have changed since the draft was
    // saved. Other tasks have no vendor-dependent shape and evaluate the draft as it is.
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

    // The property (any casing) removed, then set to the value when there is one. Anything that is not
    // an object is left for the handler to refuse.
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

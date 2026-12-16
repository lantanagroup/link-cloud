using System.Text.Json;
using System.Text.Json.Serialization;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding.Tasks;

// The serializer settings for every JSON document a task row holds (DraftJson, WorkflowJson) and for
// the values a task returns. Matches the API's global settings - camelCase, enums by name - so a
// value stored in DraftJson reads back to the UI exactly as it was sent.
public static class OnboardingTaskJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

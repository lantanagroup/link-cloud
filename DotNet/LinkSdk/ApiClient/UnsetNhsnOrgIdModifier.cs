using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using LantanaGroup.Link.Shared.Application.Models.Tenant;

namespace LantanaGroup.Link.Sdk.ApiClient;

/// <summary>
/// Leaves a facility's <c>nhsnOrgId</c> out of a request when the caller never set it.
/// </summary>
/// <remarks>
/// Tenant keeps the stored org id when an update leaves the field out and clears it when the field is null.
/// Written as null, an unset property would clear it. A model read back from Tenant has the property set,
/// so a read-modify-write still sends the stored value.
/// </remarks>
internal static class UnsetNhsnOrgIdModifier
{
    /// <summary>
    /// A <see cref="DefaultJsonTypeInfoResolver"/> modifier. Changes only <see cref="FacilityModel"/> and types
    /// derived from it.
    /// </summary>
    public static void Apply(JsonTypeInfo typeInfo)
    {
        if (!typeof(FacilityModel).IsAssignableFrom(typeInfo.Type))
        {
            return;
        }

        var property = typeInfo.Properties
            .FirstOrDefault(p => p.AttributeProvider is PropertyInfo { Name: nameof(FacilityModel.NhsnOrgId) });

        if (property is null)
        {
            return;
        }

        property.ShouldSerialize = (model, _) => ((FacilityModel)model).IsNhsnOrgIdSpecified;
    }
}

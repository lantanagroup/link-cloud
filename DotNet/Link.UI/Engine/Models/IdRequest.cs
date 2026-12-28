using System.Runtime.Serialization;
using System.ComponentModel.DataAnnotations;

namespace Automation.UI.Models;

[DataContract]
public sealed class IdRequest
{
    [NotEmptyGuid]
    [DataMember]
    public Guid Id { get; set; }
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
internal sealed class NotEmptyGuidAttribute : ValidationAttribute
{
    public NotEmptyGuidAttribute()
    {
        ErrorMessage = "Id must be a non-empty GUID.";
    }

    public override bool IsValid(object? value)
    {
        return value is Guid id && id != Guid.Empty;
    }
}

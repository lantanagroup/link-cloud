using System.Runtime.Serialization;
namespace Automation.UI.Models;

[DataContract]
public sealed class BulkDeleteRequest
{
    [DataMember]
    public List<Guid> Ids { get; set; } = [];
}

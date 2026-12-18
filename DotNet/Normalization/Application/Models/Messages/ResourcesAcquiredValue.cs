using System.Text.Json.Serialization;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.EntityFrameworkCore.Query.Internal;

namespace LantanaGroup.Link.Normalization.Application.Models.Messages;

public class ResourcesAcquiredValue
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FacilityId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PatientId { get; set; }
    public string QueryType { get; set; }
    public List<ScheduledReport> ScheduledReports { get; set; }
    public string ReportableEvent { get; set; }
    public List<string> CacheKeys { get; set; }
}

namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// Sum of stored resource counts for one resource type on a report schedule.
/// </summary>
public sealed record ResourceTypeCount(string ResourceType, int Count);
